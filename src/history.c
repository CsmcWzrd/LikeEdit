#define _XOPEN_SOURCE 700
#define _POSIX_C_SOURCE 200809L
#include "history.h"
#include "editor.h"
#include "platform.h"
#include <errno.h>
#include <limits.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#ifdef _WIN32
#ifndef _WIN32_WINNT
#define _WIN32_WINNT 0x0600
#endif
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <aclapi.h>
#include <sddl.h>
#include <fcntl.h>
#include <io.h>
#include <wchar.h>
#else
#include <fcntl.h>
#include <sys/file.h>
#include <sys/stat.h>
#include <unistd.h>
#endif

/* State files are never edited in place. The stable companion .lock file
 * serializes writers, while atomic replacement lets readers open old or new
 * complete snapshots without blocking. Keep the lock file after unlocking:
 * deleting it would let two writers lock different inodes for the same store. */
#define HISTORY_HEADER_BYTES ((size_t)24u)
#define HISTORY_TRAILER_BYTES ((size_t)4u)
#define HISTORY_LOCK_ATTEMPTS 500u
static const unsigned char history_magic[8] = {'L','E','H','I','S','T','1',0};

static int fail(char *error,size_t cap,const char *message) {
    if(error&&cap)snprintf(error,cap,"%s",message);
    return -1;
}
static int sysfail(char *error,size_t cap,const char *action) {
    if(error&&cap)snprintf(error,cap,"%s: %s",action,strerror(errno));
    return -1;
}
static char *copy_string(const char *s) {
    size_t n=strlen(s);char *p=(char *)malloc(n+1);
    if(p)memcpy(p,s,n+1);else errno=ENOMEM;
    return p;
}
static size_t bounded_length(const char *s,size_t cap) {
    size_t n=0;if(!s)return cap+1;
    while(n<=cap&&s[n])n++;
    return n;
}
static int separator(char ch) {
#ifdef _WIN32
    return ch=='/'||ch=='\\';
#else
    return ch=='/';
#endif
}
static int absolute_name(const char *p) {
    if(!p||!*p)return 0;
#ifdef _WIN32
    if(((p[0]>='A'&&p[0]<='Z')||(p[0]>='a'&&p[0]<='z'))&&p[1]==':'&&separator(p[2]))return 1;
    return separator(p[0])&&separator(p[1])&&p[2]&&p[2]!='.';
#else
    return p[0]=='/';
#endif
}
static int canonical_syntax(const char *path,size_t length) {
    if(!length||length>LE_HISTORY_MAX_PATH_BYTES||!absolute_name(path)||
       !le_utf8_validate(path,length))return 0;
    /* A recorded entry is a file, so it has no trailing separator. Do not
       normalize case or Unicode here: those can name distinct POSIX files. */
    if(separator(path[length-1]))return 0;
    size_t start=0;
    for(size_t i=0;i<=length;i++)if(i==length||separator(path[i])) {
        size_t n=i-start;
        if((n==1&&path[start]=='.')||(n==2&&path[start]=='.'&&path[start+1]=='.'))return 0;
#ifndef _WIN32
        if(!n&&i!=0)return 0;
#endif
        start=i+1;
    }
    return 1;
}
#ifdef _WIN32
static int winfail(char *error,size_t cap,const char *action) {
    DWORD code=GetLastError();
    if(error&&cap)snprintf(error,cap,"%s (Windows error %lu)",action,(unsigned long)code);
    return -1;
}
static char *environment_utf8(const wchar_t *name) {
    const wchar_t *s=_wgetenv(name);
    return s&&*s?le_wide_utf8(s):NULL;
}
static int absolute_path(const char *path,char **out,char *error,size_t cap) {
    *out=NULL;
    size_t n=bounded_length(path,LE_HISTORY_MAX_PATH_BYTES);
    if(!n||n>LE_HISTORY_MAX_PATH_BYTES||!le_utf8_validate(path,n))
        return fail(error,cap,"History path is empty, too long, or not UTF-8");
    wchar_t *w=le_path_wide(path);if(!w)return sysfail(error,cap,"Decode history path");
    DWORD needed=GetFullPathNameW(w,0,NULL,NULL);
    if(!needed){free(w);return winfail(error,cap,"Resolve history path");}
    wchar_t *full=(wchar_t *)malloc(((size_t)needed+1)*sizeof(*full));
    if(!full){free(w);return fail(error,cap,"Out of memory resolving history path");}
    DWORD actual=GetFullPathNameW(w,needed+1,full,NULL);free(w);
    if(!actual||actual>needed){free(full);return winfail(error,cap,"Resolve history path");}
    char *utf8=le_wide_utf8(full);free(full);
    if(!utf8)return sysfail(error,cap,"Encode history path");
    if(strlen(utf8)>LE_HISTORY_MAX_PATH_BYTES||!absolute_name(utf8)) {
        free(utf8);return fail(error,cap,"History path must be a bounded absolute filesystem path");
    }
    *out=utf8;return 0;
}
#else
static int absolute_path(const char *path,char **out,char *error,size_t cap) {
    *out=NULL;
    size_t n=bounded_length(path,LE_HISTORY_MAX_PATH_BYTES);
    if(!n||n>LE_HISTORY_MAX_PATH_BYTES||!le_utf8_validate(path,n))
        return fail(error,cap,"History path is empty, too long, or not UTF-8");
    char *joined=NULL;
    if(path[0]=='/')joined=copy_string(path);
    else {
        size_t capacity=256;char *cwd=NULL;
        for(;;) {
            cwd=(char *)malloc(capacity);
            if(!cwd)return fail(error,cap,"Out of memory resolving history path");
            if(getcwd(cwd,capacity))break;
            int saved=errno;free(cwd);cwd=NULL;
            if(saved!=ERANGE||capacity>LE_HISTORY_MAX_PATH_BYTES/2) {
                errno=saved;return sysfail(error,cap,"Resolve current directory");
            }
            capacity*=2;
        }
        size_t cn=strlen(cwd);
        if(n>=LE_HISTORY_MAX_PATH_BYTES||cn>LE_HISTORY_MAX_PATH_BYTES-n-1) {
            free(cwd);return fail(error,cap,"History path exceeds the path limit");
        }
        joined=(char *)malloc(cn+n+2);
        if(joined){memcpy(joined,cwd,cn);joined[cn]='/';memcpy(joined+cn+1,path,n+1);}
        free(cwd);
    }
    if(!joined)return fail(error,cap,"Out of memory resolving history path");
    /* Lexical normalization is appropriate for a store that need not yet
       exist. Existing files use realpath below, including symlink resolution. */
    char *normal=(char *)malloc(strlen(joined)+2);
    if(!normal){free(joined);return fail(error,cap,"Out of memory resolving history path");}
    size_t used=1;normal[0]='/';
    for(size_t at=0;joined[at];) {
        while(joined[at]=='/')at++;
        size_t start=at;while(joined[at]&&joined[at]!='/')at++;
        size_t length=at-start;if(!length)break;
        if(length==1&&joined[start]=='.')continue;
        if(length==2&&joined[start]=='.'&&joined[start+1]=='.') {
            while(used>1&&normal[used-1]!='/')used--;
            if(used>1)used--;
            continue;
        }
        if(used>1)normal[used++]='/';
        memcpy(normal+used,joined+start,length);used+=length;
    }
    normal[used]=0;free(joined);
    *out=normal;return 0;
}
#endif

void le_history_init(LE_History *h){if(h)memset(h,0,sizeof(*h));}
void le_history_free(LE_History *h) {
    if(!h)return;
    for(size_t i=0;i<h->count;i++)free(h->entries[i].path);
    free(h->entries);memset(h,0,sizeof(*h));
}
static char *join(const char *left,const char *right) {
    size_t a=strlen(left),b=strlen(right);
    if(a>LE_HISTORY_MAX_PATH_BYTES||b>LE_HISTORY_MAX_PATH_BYTES||
       b>=LE_HISTORY_MAX_PATH_BYTES||a>LE_HISTORY_MAX_PATH_BYTES-b-1){errno=ENAMETOOLONG;return NULL;}
    char *p=(char *)malloc(a+b+2);if(!p){errno=ENOMEM;return NULL;}
    memcpy(p,left,a);p[a]='/';memcpy(p+a+1,right,b+1);return p;
}
int le_history_default_path(char **out,char *error,size_t cap) {
    if(!out)return fail(error,cap,"Missing history path output");
    *out=NULL;char *chosen=NULL;
#ifdef _WIN32
    char *override=environment_utf8(L"LIKEEDIT_HISTORY_FILE");
    if(override){int rc=absolute_path(override,out,error,cap);free(override);return rc;}
    char *base=environment_utf8(L"LOCALAPPDATA");
    if(!base||!absolute_name(base)){free(base);return fail(error,cap,"LOCALAPPDATA must identify an absolute per-user directory");}
    chosen=join(base,"LikeEdit/history.v1");free(base);
#else
    const char *override=getenv("LIKEEDIT_HISTORY_FILE");
    if(override&&*override)return absolute_path(override,out,error,cap);
    const char *home=getenv("HOME");
#ifdef __APPLE__
    if(!home||!*home||!absolute_name(home))return fail(error,cap,"HOME must identify an absolute per-user directory");
    chosen=join(home,"Library/Application Support/LikeEdit/history.v1");
#else
    const char *state=getenv("XDG_STATE_HOME");
    if(state&&*state&&absolute_name(state))chosen=join(state,"likeedit/history.v1");
    else {
        if(!home||!*home||!absolute_name(home))return fail(error,cap,"HOME or XDG_STATE_HOME must identify an absolute per-user directory");
        chosen=join(home,".local/state/likeedit/history.v1");
    }
#endif
#endif
    if(!chosen)return sysfail(error,cap,"Build history location");
    int rc=absolute_path(chosen,out,error,cap);free(chosen);return rc;
}
int le_history_canonicalize(const char *path,char **out,char *error,size_t cap) {
    if(!out)return fail(error,cap,"Missing canonical path output");
    *out=NULL;
    size_t length=bounded_length(path,LE_HISTORY_MAX_PATH_BYTES);
    if(!length||length>LE_HISTORY_MAX_PATH_BYTES||!le_utf8_validate(path,length))
        return fail(error,cap,"Opened file path is empty, too long, or not UTF-8");
#ifdef _WIN32
    wchar_t *w=le_path_wide(path);if(!w)return sysfail(error,cap,"Decode opened file path");
    HANDLE f=CreateFileW(w,FILE_READ_ATTRIBUTES,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,
                         NULL,OPEN_EXISTING,FILE_FLAG_BACKUP_SEMANTICS,NULL);
    free(w);
    if(f==INVALID_HANDLE_VALUE)return winfail(error,cap,"Resolve opened file");
    BY_HANDLE_FILE_INFORMATION info;
    if(GetFileType(f)!=FILE_TYPE_DISK||!GetFileInformationByHandle(f,&info)||
       (info.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)) {
        CloseHandle(f);return fail(error,cap,"History only records existing regular files");
    }
    DWORD needed=GetFinalPathNameByHandleW(f,NULL,0,FILE_NAME_NORMALIZED|VOLUME_NAME_DOS);
    if(!needed){CloseHandle(f);return winfail(error,cap,"Canonicalize opened file");}
    wchar_t *full=(wchar_t *)malloc(((size_t)needed+1)*sizeof(*full));
    if(!full){CloseHandle(f);return fail(error,cap,"Out of memory canonicalizing opened file");}
    DWORD actual=GetFinalPathNameByHandleW(f,full,needed+1,FILE_NAME_NORMALIZED|VOLUME_NAME_DOS);
    CloseHandle(f);
    if(!actual||actual>needed){free(full);return winfail(error,cap,"Canonicalize opened file");}
    /* Preserve the extended prefix. It works for both short and long Unicode
       paths and gives all aliases one spelling independent of argv spelling. */
    char *canonical=le_wide_utf8(full);free(full);
    if(!canonical)return sysfail(error,cap,"Encode canonical file path");
#else
    char *canonical=realpath(path,NULL);
    if(!canonical)return sysfail(error,cap,"Resolve opened file");
    struct stat st;
    if(stat(canonical,&st)) {free(canonical);return sysfail(error,cap,"Inspect opened file");}
    if(!S_ISREG(st.st_mode)){free(canonical);return fail(error,cap,"History only records existing regular files");}
#endif
    if(!canonical_syntax(canonical,strlen(canonical))) {
        free(canonical);return fail(error,cap,"Canonical file path is unsupported or exceeds 32768 UTF-8 bytes");
    }
    *out=canonical;return 0;
}

typedef struct {
    const char *path;
#ifdef _WIN32
    wchar_t *wide;
#endif
} PathKey;
static int key_compare(const void *left,const void *right) {
    const PathKey *a=(const PathKey *)left,*b=(const PathKey *)right;
#ifdef _WIN32
    int rc=CompareStringOrdinal(a->wide,-1,b->wide,-1,TRUE);
    return rc==CSTR_LESS_THAN?-1:rc==CSTR_GREATER_THAN?1:0;
#else
    return strcmp(a->path,b->path);
#endif
}
static int paths_equal(const char *a,const char *b) {
    if(!strcmp(a,b))return 1;
#ifdef _WIN32
    wchar_t *wa=le_path_wide(a),*wb=le_path_wide(b);
    if(!wa||!wb){free(wa);free(wb);return -1;}
    int eq=CompareStringOrdinal(wa,-1,wb,-1,TRUE)==CSTR_EQUAL;
    free(wa);free(wb);return eq;
#else
    return 0;
#endif
}
static int validate_history(const LE_History *h,size_t *payload,char *error,size_t cap) {
    if(!h||h->count>LE_HISTORY_MAX_ENTRIES||(h->count&&!h->entries))
        return fail(error,cap,"Invalid history entry count");
    size_t total=0;
    PathKey *keys=h->count?(PathKey *)calloc(h->count,sizeof(*keys)):NULL;
    if(h->count&&!keys)return fail(error,cap,"Out of memory validating history");
    int rc=0;
    for(size_t i=0;i<h->count;i++) {
        size_t n=bounded_length(h->entries[i].path,LE_HISTORY_MAX_PATH_BYTES);
        if(!canonical_syntax(h->entries[i].path,n)) {rc=fail(error,cap,"History contains an invalid absolute UTF-8 path");break;}
        if(total>LE_HISTORY_MAX_STORE_BYTES-HISTORY_HEADER_BYTES-HISTORY_TRAILER_BYTES-12-n) {
            rc=fail(error,cap,"History exceeds the 64 MiB storage limit");break;
        }
        total+=12+n;keys[i].path=h->entries[i].path;
#ifdef _WIN32
        keys[i].wide=le_path_wide(h->entries[i].path);
        if(!keys[i].wide){rc=fail(error,cap,"Out of memory validating history paths");break;}
#endif
    }
    if(!rc&&h->count>1) {
        qsort(keys,h->count,sizeof(*keys),key_compare);
        for(size_t i=1;i<h->count;i++)if(!key_compare(&keys[i-1],&keys[i])) {
            rc=fail(error,cap,"History contains duplicate paths");break;
        }
    }
#ifdef _WIN32
    for(size_t i=0;i<h->count;i++)free(keys[i].wide);
#endif
    free(keys);if(!rc&&payload)*payload=total;return rc;
}
int le_history_insert(LE_History *h,const char *path,uint64_t epoch,char *error,size_t cap) {
    if(!h||h->count>LE_HISTORY_MAX_ENTRIES||(h->count&&!h->entries))return fail(error,cap,"Invalid history state");
    size_t length=bounded_length(path,LE_HISTORY_MAX_PATH_BYTES);
    if(!canonical_syntax(path,length))return fail(error,cap,"History requires a normalized absolute UTF-8 file path");
    size_t found=SIZE_MAX,total=HISTORY_HEADER_BYTES+HISTORY_TRAILER_BYTES;
    for(size_t i=0;i<h->count;i++) {
        if(!h->entries[i].path)return fail(error,cap,"Invalid history state");
        size_t n=bounded_length(h->entries[i].path,LE_HISTORY_MAX_PATH_BYTES);
        if(n>LE_HISTORY_MAX_PATH_BYTES||total>LE_HISTORY_MAX_STORE_BYTES-12-n)
            return fail(error,cap,"History exceeds its bounded storage size");
        total+=12+n;
        int eq=paths_equal(h->entries[i].path,path);
        if(eq<0)return fail(error,cap,"Out of memory comparing history paths");
        if(eq)found=i;
    }
    size_t removed=found;
    if(removed==SIZE_MAX&&h->count==LE_HISTORY_MAX_ENTRIES)removed=h->count-1;
    if(removed!=SIZE_MAX)total-=12+strlen(h->entries[removed].path);
    if(total>LE_HISTORY_MAX_STORE_BYTES-12-length)return fail(error,cap,"History exceeds the 64 MiB storage limit");
    char *fresh=copy_string(path);if(!fresh)return fail(error,cap,"Out of memory recording history");
    if(found!=SIZE_MAX) {
        free(h->entries[found].path);
        memmove(h->entries+1,h->entries,found*sizeof(*h->entries));
    } else if(h->count==LE_HISTORY_MAX_ENTRIES) {
        free(h->entries[h->count-1].path);
        memmove(h->entries+1,h->entries,(h->count-1)*sizeof(*h->entries));
    } else {
        LE_HistoryEntry *entries=(LE_HistoryEntry *)realloc(h->entries,(h->count+1)*sizeof(*entries));
        if(!entries){free(fresh);return fail(error,cap,"Out of memory recording history");}
        h->entries=entries;
        memmove(h->entries+1,h->entries,h->count*sizeof(*h->entries));h->count++;
    }
    h->entries[0].path=fresh;h->entries[0].last_opened=epoch;return 0;
}

typedef struct {uint32_t value,table[256];} Crc;
static void crc_init(Crc *c) {
    c->value=UINT32_MAX;
    for(unsigned i=0;i<256;i++) {
        uint32_t v=i;
        for(unsigned j=0;j<8;j++)v=(v>>1)^((v&1)?UINT32_C(0xedb88320):0);
        c->table[i]=v;
    }
}
static void crc_update(Crc *c,const void *data,size_t length) {
    const unsigned char *p=(const unsigned char *)data;
    for(size_t i=0;i<length;i++)c->value=c->table[(c->value^p[i])&255]^(c->value>>8);
}
static void put32(unsigned char *p,uint32_t v){for(unsigned i=0;i<4;i++)p[i]=(unsigned char)(v>>(8*i));}
static void put64(unsigned char *p,uint64_t v){for(unsigned i=0;i<8;i++)p[i]=(unsigned char)(v>>(8*i));}
static uint32_t get32(const unsigned char *p){uint32_t v=0;for(unsigned i=0;i<4;i++)v|=(uint32_t)p[i]<<(8*i);return v;}
static uint64_t get64(const unsigned char *p){uint64_t v=0;for(unsigned i=0;i<8;i++)v|=(uint64_t)p[i]<<(8*i);return v;}
static int write_piece(FILE *f,Crc *c,const void *p,size_t n) {
    if(n&&fwrite(p,1,n,f)!=n)return -1;
    crc_update(c,p,n);return 0;
}
int le_history_write_snapshot(FILE *stream,const LE_History *h,char *error,size_t cap) {
    if(!stream)return fail(error,cap,"Missing history output stream");
    size_t payload=0;if(validate_history(h,&payload,error,cap))return -1;
    unsigned char header[24],record[12],trailer[4];
    memcpy(header,history_magic,8);put32(header+8,1);put32(header+12,(uint32_t)h->count);put64(header+16,payload);
    Crc crc;crc_init(&crc);
    if(write_piece(stream,&crc,header,sizeof(header)))return sysfail(error,cap,"Write history snapshot");
    for(size_t i=0;i<h->count;i++) {
        size_t length=strlen(h->entries[i].path);
        put32(record,(uint32_t)length);put64(record+4,h->entries[i].last_opened);
        if(write_piece(stream,&crc,record,sizeof(record))||write_piece(stream,&crc,h->entries[i].path,length))
            return sysfail(error,cap,"Write history snapshot");
    }
    put32(trailer,crc.value^UINT32_MAX);
    if(fwrite(trailer,1,sizeof(trailer),stream)!=sizeof(trailer)||ferror(stream))return sysfail(error,cap,"Write history checksum");
    return 0;
}
static int decode_snapshot(const unsigned char *raw,size_t size,LE_History *out,char *error,size_t cap) {
    if(size<HISTORY_HEADER_BYTES+HISTORY_TRAILER_BYTES||size>LE_HISTORY_MAX_STORE_BYTES)
        return fail(error,cap,"History file is truncated or exceeds the storage limit; explicit clear can reset it");
    if(memcmp(raw,history_magic,8)||get32(raw+8)!=1)
        return fail(error,cap,"History format is corrupt or unsupported; explicit clear can reset it");
    uint32_t count=get32(raw+12);uint64_t payload=get64(raw+16);
    if(count>LE_HISTORY_MAX_ENTRIES||payload!=size-HISTORY_HEADER_BYTES-HISTORY_TRAILER_BYTES)
        return fail(error,cap,"History count or length is corrupt; explicit clear can reset it");
    Crc crc;crc_init(&crc);crc_update(&crc,raw,size-HISTORY_TRAILER_BYTES);
    if((crc.value^UINT32_MAX)!=get32(raw+size-HISTORY_TRAILER_BYTES))
        return fail(error,cap,"History checksum is invalid; explicit clear can reset it");
    LE_History h={0};
    h.entries=count?(LE_HistoryEntry *)calloc(count,sizeof(*h.entries)):NULL;
    if(count&&!h.entries)return fail(error,cap,"Out of memory loading history");
    size_t at=HISTORY_HEADER_BYTES,end=size-HISTORY_TRAILER_BYTES;
    for(uint32_t i=0;i<count;i++) {
        if(end-at<12)goto corrupt;
        size_t length=get32(raw+at);uint64_t epoch=get64(raw+at+4);at+=12;
        if(!length||length>LE_HISTORY_MAX_PATH_BYTES||length>end-at||memchr(raw+at,0,length))goto corrupt;
        char *path=(char *)malloc(length+1);
        if(!path){le_history_free(&h);return fail(error,cap,"Out of memory loading history paths");}
        memcpy(path,raw+at,length);path[length]=0;at+=length;
        h.entries[h.count].path=path;h.entries[h.count].last_opened=epoch;h.count++;
        if(!canonical_syntax(path,length))goto corrupt;
    }
    if(at!=end)goto corrupt;
    if(validate_history(&h,NULL,error,cap)){le_history_free(&h);return -1;}
    *out=h;return 0;
corrupt:
    le_history_free(&h);return fail(error,cap,"History records are corrupt; explicit clear can reset them");
}

typedef struct {
    char *path,*parent,*base;
#ifdef _WIN32
    HANDLE parent_handle,lock_handle;
    PSECURITY_DESCRIPTOR security;
    SECURITY_ATTRIBUTES attributes;
#else
    int dirfd,lockfd;
#endif
} Store;
static void store_init(Store *s) {
    memset(s,0,sizeof(*s));
#ifdef _WIN32
    s->parent_handle=s->lock_handle=INVALID_HANDLE_VALUE;
#else
    s->dirfd=s->lockfd=-1;
#endif
}
static void store_close(Store *s) {
#ifdef _WIN32
    if(s->lock_handle!=INVALID_HANDLE_VALUE){OVERLAPPED ov={0};(void)UnlockFileEx(s->lock_handle,0,1,0,&ov);CloseHandle(s->lock_handle);}
    if(s->parent_handle!=INVALID_HANDLE_VALUE)CloseHandle(s->parent_handle);
    if(s->security)LocalFree(s->security);
#else
    if(s->lockfd>=0){(void)flock(s->lockfd,LOCK_UN);close(s->lockfd);}
    if(s->dirfd>=0)close(s->dirfd);
#endif
    free(s->path);free(s->parent);free(s->base);store_init(s);
}
static int split_store(Store *s,const char *custom,char *error,size_t cap) {
    if(custom?absolute_path(custom,&s->path,error,cap):le_history_default_path(&s->path,error,cap))return -1;
    size_t length=strlen(s->path),last=SIZE_MAX;
    for(size_t i=0;i<length;i++)if(separator(s->path[i]))last=i;
    if(last==SIZE_MAX||last+1==length)return fail(error,cap,"History store needs a filename");
    s->base=copy_string(s->path+last+1);
    size_t parent_size=last?last:1;
#ifdef _WIN32
    if(last==2&&s->path[1]==':')parent_size=3;
    if(last==6&&!strncmp(s->path,"\\\\?\\",4)&&s->path[5]==':')parent_size=7;
#endif
    s->parent=(char *)malloc(parent_size+1);
    if(!s->base||!s->parent)return fail(error,cap,"Out of memory resolving history store");
    memcpy(s->parent,s->path,parent_size);s->parent[parent_size]=0;return 0;
}
#ifdef _WIN32
static int token_user(TOKEN_USER **out,char *error,size_t cap) {
    *out=NULL;HANDLE token=NULL;DWORD size=0;
    if(!OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&token))return winfail(error,cap,"Inspect history user");
    (void)GetTokenInformation(token,TokenUser,NULL,0,&size);
    if(!size){CloseHandle(token);return winfail(error,cap,"Inspect history user");}
    TOKEN_USER *user=(TOKEN_USER *)malloc(size);
    if(!user){CloseHandle(token);return fail(error,cap,"Out of memory identifying history user");}
    if(!GetTokenInformation(token,TokenUser,user,size,&size)){free(user);CloseHandle(token);return winfail(error,cap,"Inspect history user");}
    CloseHandle(token);*out=user;return 0;
}
static int private_security(Store *s,char *error,size_t cap) {
    TOKEN_USER *user=NULL;if(token_user(&user,error,cap))return -1;
    LPWSTR sid=NULL;
    if(!ConvertSidToStringSidW(user->User.Sid,&sid)){free(user);return winfail(error,cap,"Create private history permissions");}
    size_t size=2*wcslen(sid)+90;
    wchar_t *sddl=(wchar_t *)malloc(size*sizeof(*sddl));
    if(!sddl){LocalFree(sid);free(user);return fail(error,cap,"Out of memory securing history");}
    int written=swprintf(sddl,size,L"O:%lsD:P(A;OICI;FA;;;%ls)(A;OICI;FA;;;SY)",sid,sid);
    LocalFree(sid);free(user);
    if(written<0||!ConvertStringSecurityDescriptorToSecurityDescriptorW(sddl,SDDL_REVISION_1,&s->security,NULL)) {
        free(sddl);return winfail(error,cap,"Create private history permissions");
    }
    free(sddl);s->attributes.nLength=sizeof(s->attributes);s->attributes.lpSecurityDescriptor=s->security;s->attributes.bInheritHandle=FALSE;return 0;
}
static int owned_handle(HANDLE h,int directory,char *error,size_t cap) {
    BY_HANDLE_FILE_INFORMATION info;
    if(GetFileType(h)!=FILE_TYPE_DISK||!GetFileInformationByHandle(h,&info))return winfail(error,cap,"Inspect history storage");
    if((info.dwFileAttributes&FILE_ATTRIBUTE_REPARSE_POINT)||
       ((info.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)!=0)!=directory||(!directory&&info.nNumberOfLinks!=1))
        return fail(error,cap,"History storage must be an ordinary unlinked file or real private directory");
    PSID owner=NULL;PSECURITY_DESCRIPTOR descriptor=NULL;
    DWORD code=GetSecurityInfo(h,SE_FILE_OBJECT,OWNER_SECURITY_INFORMATION,&owner,NULL,NULL,NULL,&descriptor);
    if(code!=ERROR_SUCCESS){SetLastError(code);return winfail(error,cap,"Verify history ownership");}
    TOKEN_USER *user=NULL;int rc=token_user(&user,error,cap);
    if(!rc&&!EqualSid(owner,user->User.Sid)) {
        /* Elevated Windows sessions can use a token default owner group for
           pre-existing per-user directories. Accept only that actual token
           owner, never an arbitrary group in the user's memberships. Files
           created here explicitly name the user SID as owner. */
        HANDLE token=NULL;DWORD bytes=0;TOKEN_OWNER *token_owner=NULL;int allowed=0;
        if(OpenProcessToken(GetCurrentProcess(),TOKEN_QUERY,&token)) {
            (void)GetTokenInformation(token,TokenOwner,NULL,0,&bytes);
            if(bytes)token_owner=(TOKEN_OWNER *)malloc(bytes);
            if(token_owner&&GetTokenInformation(token,TokenOwner,token_owner,bytes,&bytes))
                allowed=EqualSid(owner,token_owner->Owner)!=0;
            free(token_owner);CloseHandle(token);
        }
        if(!allowed)rc=fail(error,cap,"History storage must be owned by the current user");
    }
    free(user);LocalFree(descriptor);return rc;
}
static int make_directories(Store *s,char *error,size_t cap) {
    wchar_t *path=le_path_wide(s->parent);if(!path)return sysfail(error,cap,"Decode history directory");
    size_t length=wcslen(path),start=0;
    if(length>=3&&path[1]==L':')start=3;
    else if(length>=7&&!wcsncmp(path,L"\\\\?\\",4)&&path[5]==L':')start=7;
    else if(length>=2&&path[0]==L'\\'&&path[1]==L'\\') {
        start=!wcsncmp(path,L"\\\\?\\UNC\\",8)?8:2;
        for(int components=0;components<2&&start<length;components++) {
            while(start<length&&path[start]!=L'\\')start++;
            if(start<length)start++;
        }
    }
    for(size_t i=start;i<=length;i++)if(i==length||path[i]==L'\\') {
        wchar_t saved=path[i];path[i]=0;
        if(*path&&!CreateDirectoryW(path,&s->attributes)) {
            DWORD code=GetLastError();
            if(code!=ERROR_ALREADY_EXISTS){free(path);SetLastError(code);return winfail(error,cap,"Create private history directory");}
            DWORD attrs=GetFileAttributesW(path);
            if(attrs==INVALID_FILE_ATTRIBUTES||!(attrs&FILE_ATTRIBUTE_DIRECTORY)) {free(path);return fail(error,cap,"History directory contains a non-directory component");}
        }
        path[i]=saved;
    }
    free(path);return 0;
}
static int store_open(Store *s,const char *path,int create,char *error,size_t cap) {
    store_init(s);if(split_store(s,path,error,cap))return -1;
    if(create&&(private_security(s,error,cap)||make_directories(s,error,cap)))return -1;
    wchar_t *parent=le_path_wide(s->parent);if(!parent)return sysfail(error,cap,"Decode history directory");
    s->parent_handle=CreateFileW(parent,FILE_READ_ATTRIBUTES|READ_CONTROL,
        FILE_SHARE_READ|FILE_SHARE_WRITE,NULL,OPEN_EXISTING,
        FILE_FLAG_BACKUP_SEMANTICS|FILE_FLAG_OPEN_REPARSE_POINT,NULL);
    free(parent);
    if(s->parent_handle==INVALID_HANDLE_VALUE) {
        DWORD code=GetLastError();if(!create&&(code==ERROR_FILE_NOT_FOUND||code==ERROR_PATH_NOT_FOUND))return 1;
        return winfail(error,cap,"Open private history directory");
    }
    return owned_handle(s->parent_handle,1,error,cap);
}
static int store_lock(Store *s,char *error,size_t cap) {
    size_t n=strlen(s->path);char *lock=(char *)malloc(n+6);
    if(!lock)return fail(error,cap,"Out of memory locking history");
    memcpy(lock,s->path,n);memcpy(lock+n,".lock",6);
    wchar_t *w=le_path_wide(lock);free(lock);if(!w)return sysfail(error,cap,"Decode history lock path");
    s->lock_handle=CreateFileW(w,GENERIC_READ|GENERIC_WRITE|READ_CONTROL,
        FILE_SHARE_READ|FILE_SHARE_WRITE,&s->attributes,OPEN_ALWAYS,FILE_FLAG_OPEN_REPARSE_POINT,NULL);
    free(w);
    if(s->lock_handle==INVALID_HANDLE_VALUE)return winfail(error,cap,"Open history lock");
    if(owned_handle(s->lock_handle,0,error,cap))return -1;
    OVERLAPPED ov={0};
    for(unsigned attempt=0;attempt<HISTORY_LOCK_ATTEMPTS;attempt++) {
        if(LockFileEx(s->lock_handle,LOCKFILE_EXCLUSIVE_LOCK|LOCKFILE_FAIL_IMMEDIATELY,0,1,0,&ov))return 0;
        DWORD code=GetLastError();if(code!=ERROR_LOCK_VIOLATION)return winfail(error,cap,"Lock history");
        Sleep(10);
    }
    return fail(error,cap,"History is busy; timed out waiting for another writer");
}
static int store_stream(Store *s,FILE **stream,size_t *size,int metadata_only,char *error,size_t cap) {
    *stream=NULL;*size=0;wchar_t *path=le_path_wide(s->path);if(!path)return sysfail(error,cap,"Decode history file path");
    HANDLE h=CreateFileW(path,GENERIC_READ|READ_CONTROL,FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,
                         NULL,OPEN_EXISTING,FILE_FLAG_OPEN_REPARSE_POINT,NULL);
    free(path);
    if(h==INVALID_HANDLE_VALUE){DWORD code=GetLastError();if(code==ERROR_FILE_NOT_FOUND||code==ERROR_PATH_NOT_FOUND)return 1;return winfail(error,cap,"Open history file");}
    if(owned_handle(h,0,error,cap)){CloseHandle(h);return -1;}
    LARGE_INTEGER length;
    if(!GetFileSizeEx(h,&length)){CloseHandle(h);return winfail(error,cap,"Read history file size");}
    if(length.QuadPart<0||(!metadata_only&&(uint64_t)length.QuadPart>LE_HISTORY_MAX_STORE_BYTES)){CloseHandle(h);return fail(error,cap,"History exceeds the 64 MiB storage limit");}
    int fd=_open_osfhandle((intptr_t)h,_O_RDONLY|_O_BINARY);
    if(fd<0){CloseHandle(h);return sysfail(error,cap,"Open history stream");}
    *stream=_fdopen(fd,"rb");if(!*stream){_close(fd);return sysfail(error,cap,"Open history stream");}
    *size=metadata_only?0:(size_t)length.QuadPart;return 0;
}
static int store_write(Store *s,const LE_History *h,char *error,size_t cap) {
    char suffix[128];char *temporary=NULL;FILE *f=NULL;
    for(unsigned attempt=0;attempt<100;attempt++) {
        snprintf(suffix,sizeof(suffix),".likeedit-history-%lu-%lu-%llu-%u.tmp",(unsigned long)GetCurrentProcessId(),
            (unsigned long)GetCurrentThreadId(),(unsigned long long)GetTickCount64(),attempt);
        temporary=join(s->parent,suffix);if(!temporary)return sysfail(error,cap,"Create history temporary path");
        wchar_t *w=le_path_wide(temporary);if(!w){free(temporary);return sysfail(error,cap,"Decode history temporary path");}
        HANDLE handle=CreateFileW(w,GENERIC_READ|GENERIC_WRITE|READ_CONTROL,0,&s->attributes,CREATE_NEW,
                                  FILE_ATTRIBUTE_NORMAL|FILE_FLAG_WRITE_THROUGH,NULL);free(w);
        if(handle==INVALID_HANDLE_VALUE) {
            DWORD code=GetLastError();free(temporary);temporary=NULL;
            if(code==ERROR_FILE_EXISTS||code==ERROR_ALREADY_EXISTS)continue;
            return winfail(error,cap,"Create private history temporary file");
        }
        int fd=_open_osfhandle((intptr_t)handle,_O_RDWR|_O_BINARY);
        if(fd<0){CloseHandle(handle);le_remove_file(temporary);free(temporary);return sysfail(error,cap,"Open history temporary stream");}
        f=_fdopen(fd,"wb");if(!f){_close(fd);le_remove_file(temporary);free(temporary);return sysfail(error,cap,"Open history temporary stream");}
        break;
    }
    if(!f)return fail(error,cap,"Cannot allocate a unique history temporary file");
    int rc=le_history_write_snapshot(f,h,error,cap);
    if(!rc&&(fflush(f)||le_file_sync(f)))rc=sysfail(error,cap,"Flush history before replacement");
    if(fclose(f)&&!rc)rc=sysfail(error,cap,"Close history temporary file");
    if(!rc&&le_replace_file(temporary,s->path))rc=sysfail(error,cap,"Atomically replace history");
    if(rc)le_remove_file(temporary);
    free(temporary);return rc;
}
#else
#ifndef O_CLOEXEC
#define O_CLOEXEC 0
#endif
#ifndef O_NOFOLLOW
#error LikeEdit history requires O_NOFOLLOW for safe POSIX state files
#endif
static int owned_fd(int fd,int directory,int require_private,char *error,size_t cap) {
    struct stat st;
    if(fstat(fd,&st))return sysfail(error,cap,"Inspect history storage");
    if((directory?!S_ISDIR(st.st_mode):!S_ISREG(st.st_mode))||(!directory&&st.st_nlink!=1))
        return fail(error,cap,"History storage must be an ordinary unlinked file or real private directory");
    if(st.st_uid!=geteuid())return fail(error,cap,"History storage must be owned by the current user");
    if(directory?(st.st_mode&0022):(require_private&&(st.st_mode&0077)))
        return fail(error,cap,directory?"History directory must not be writable by other users":"History file permissions must be private (0600 or stricter)");
    return 0;
}
static int make_directories(const char *parent,char *error,size_t cap) {
    char *path=copy_string(parent);if(!path)return fail(error,cap,"Out of memory creating history directory");
    size_t n=strlen(path);
    for(size_t i=1;i<=n;i++)if(i==n||path[i]=='/') {
        char saved=path[i];path[i]=0;
        if(mkdir(path,0700)&&errno!=EEXIST){free(path);return sysfail(error,cap,"Create private history directory");}
        struct stat st;
        /* Existing ancestors may be ordinary user/system symlinks (e.g. a
           relocated HOME). The final private parent is opened with NOFOLLOW. */
        if(stat(path,&st)||!S_ISDIR(st.st_mode)){free(path);return fail(error,cap,"History directory contains a non-directory component");}
        path[i]=saved;
    }
    free(path);return 0;
}
static int store_open(Store *s,const char *path,int create,char *error,size_t cap) {
    store_init(s);if(split_store(s,path,error,cap))return -1;
    if(create&&make_directories(s->parent,error,cap))return -1;
    s->dirfd=open(s->parent,O_RDONLY|O_DIRECTORY|O_NOFOLLOW|O_CLOEXEC);
    if(s->dirfd<0){if(!create&&errno==ENOENT)return 1;return sysfail(error,cap,"Open private history directory");}
    return owned_fd(s->dirfd,1,1,error,cap);
}
static int store_lock(Store *s,char *error,size_t cap) {
    size_t n=strlen(s->base);char *name=(char *)malloc(n+6);
    if(!name)return fail(error,cap,"Out of memory locking history");
    memcpy(name,s->base,n);memcpy(name+n,".lock",6);
    s->lockfd=openat(s->dirfd,name,O_RDWR|O_CREAT|O_NOFOLLOW|O_NONBLOCK|O_CLOEXEC,0600);
    if(s->lockfd<0){free(name);return sysfail(error,cap,"Open private history lock");}
    if(owned_fd(s->lockfd,0,1,error,cap)){free(name);return -1;}
    for(unsigned attempt=0;attempt<HISTORY_LOCK_ATTEMPTS;attempt++) {
        if(!flock(s->lockfd,LOCK_EX|LOCK_NB)) {
            struct stat actual,named;
            if(fstat(s->lockfd,&actual)||fstatat(s->dirfd,name,&named,AT_SYMLINK_NOFOLLOW)||
               actual.st_dev!=named.st_dev||actual.st_ino!=named.st_ino||actual.st_nlink!=1) {
                free(name);return fail(error,cap,"History lock changed while waiting");
            }
            free(name);return 0;
        }
        if(errno==EINTR){attempt--;continue;}
        if(errno!=EWOULDBLOCK&&errno!=EAGAIN){free(name);return sysfail(error,cap,"Lock history");}
        struct timespec delay={0,10000000};while(nanosleep(&delay,&delay)&&errno==EINTR){}
    }
    free(name);return fail(error,cap,"History is busy; timed out waiting for another writer");
}
static int store_stream(Store *s,FILE **stream,size_t *size,int metadata_only,char *error,size_t cap) {
    *stream=NULL;*size=0;
    int fd=openat(s->dirfd,s->base,O_RDONLY|O_NOFOLLOW|O_NONBLOCK|O_CLOEXEC);
    if(fd<0){if(errno==ENOENT)return 1;return sysfail(error,cap,"Open private history file");}
    if(owned_fd(fd,0,!metadata_only,error,cap)){close(fd);return -1;}
    struct stat st;
    if(fstat(fd,&st)){close(fd);return sysfail(error,cap,"Read history file size");}
    if(st.st_size<0||(!metadata_only&&(uintmax_t)st.st_size>LE_HISTORY_MAX_STORE_BYTES)){close(fd);return fail(error,cap,"History exceeds the 64 MiB storage limit");}
    *stream=fdopen(fd,"rb");if(!*stream){close(fd);return sysfail(error,cap,"Open history stream");}
    *size=metadata_only?0:(size_t)st.st_size;return 0;
}
static int store_write(Store *s,const LE_History *h,char *error,size_t cap) {
    char name[128];FILE *f=NULL;struct timespec now;
    if(clock_gettime(CLOCK_REALTIME,&now))return sysfail(error,cap,"Create history temporary name");
    for(unsigned attempt=0;attempt<100;attempt++) {
        snprintf(name,sizeof(name),".likeedit-history-%ld-%lld-%ld-%u.tmp",(long)getpid(),
                 (long long)now.tv_sec,now.tv_nsec,attempt);
        int fd=openat(s->dirfd,name,O_WRONLY|O_CREAT|O_EXCL|O_NOFOLLOW|O_CLOEXEC,0600);
        if(fd<0){if(errno==EEXIST)continue;return sysfail(error,cap,"Create private history temporary file");}
        if(fchmod(fd,0600)){int saved=errno;close(fd);unlinkat(s->dirfd,name,0);errno=saved;return sysfail(error,cap,"Set private history permissions");}
        f=fdopen(fd,"wb");
        if(!f){int saved=errno;close(fd);unlinkat(s->dirfd,name,0);errno=saved;return sysfail(error,cap,"Open history temporary stream");}
        break;
    }
    if(!f)return fail(error,cap,"Cannot allocate a unique history temporary file");
    int rc=le_history_write_snapshot(f,h,error,cap);
    if(!rc&&(fflush(f)||fsync(fileno(f))))rc=sysfail(error,cap,"Flush history before replacement");
    if(fclose(f)&&!rc)rc=sysfail(error,cap,"Close history temporary file");
    if(!rc&&renameat(s->dirfd,name,s->dirfd,s->base))rc=sysfail(error,cap,"Atomically replace history");
    if(rc)(void)unlinkat(s->dirfd,name,0);
    else if(fsync(s->dirfd))rc=sysfail(error,cap,"History updated, but directory durability could not be confirmed");
    return rc;
}
#endif

static int read_store(Store *s,LE_History *out,char *error,size_t cap) {
    FILE *f=NULL;size_t size=0;int opened=store_stream(s,&f,&size,0,error,cap);
    if(opened)return opened==1?0:-1;
    unsigned char *raw=(unsigned char *)malloc(size?size:1);
    if(!raw){fclose(f);return fail(error,cap,"Out of memory reading history");}
    size_t got=fread(raw,1,size,f);int extra=fgetc(f),bad=ferror(f);
    if(fclose(f))bad=1;
    int rc;
    if(got!=size||extra!=EOF||bad)rc=fail(error,cap,"History changed during reading or could not be read completely");
    else rc=decode_snapshot(raw,size,out,error,cap);
    free(raw);return rc;
}
int le_history_load(LE_History *history,const char *path,char *error,size_t cap) {
    if(!history)return fail(error,cap,"Missing history result");
    Store store;int opened=store_open(&store,path,0,error,cap);
    LE_History fresh={0};int rc=opened<0?-1:opened>0?0:read_store(&store,&fresh,error,cap);
    store_close(&store);
    if(!rc){le_history_free(history);*history=fresh;}
    else le_history_free(&fresh);
    return rc;
}
int le_history_record(const char *store_path,const char *file_path,char *error,size_t cap) {
    char *canonical=NULL;if(le_history_canonicalize(file_path,&canonical,error,cap))return -1;
    Store store;LE_History history={0};
    int rc=store_open(&store,store_path,1,error,cap);
    if(!rc)rc=store_lock(&store,error,cap);
    if(!rc)rc=read_store(&store,&history,error,cap);
    time_t now=time(NULL);
    if(!rc&&now==(time_t)-1)rc=fail(error,cap,"Cannot obtain the history timestamp");
    if(!rc)rc=le_history_insert(&history,canonical,(uint64_t)now,error,cap);
    if(!rc)rc=store_write(&store,&history,error,cap);
    le_history_free(&history);store_close(&store);free(canonical);return rc;
}
int le_history_clear(const char *path,char *error,size_t cap) {
    Store store;LE_History empty={0};int rc=store_open(&store,path,1,error,cap);
    if(!rc)rc=store_lock(&store,error,cap);
    if(!rc) {
        /* Clear is explicit recovery: validate file identity/ownership without
           parsing the old bytes, then commit the empty state under the lock. */
        FILE *f=NULL;size_t ignored=0;int present=store_stream(&store,&f,&ignored,1,error,cap);
        if(present<0)rc=-1;
        else if(f&&fclose(f))rc=sysfail(error,cap,"Close old history before clear");
    }
    if(!rc)rc=store_write(&store,&empty,error,cap);
    store_close(&store);return rc;
}
