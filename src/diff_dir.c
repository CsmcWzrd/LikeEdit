#define _POSIX_C_SOURCE 200809L
#include "diff_dir.h"
#include "platform.h"
#include <errno.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

#ifdef _WIN32
#include <windows.h>
#include <fcntl.h>
#include <io.h>
#else
#include <dirent.h>
#include <fcntl.h>
#include <sys/stat.h>
#include <unistd.h>
#endif

#define MAX_NAME_STORAGE ((size_t)64u * 1024u * 1024u)

typedef struct {
    char *relative;
    LE_PathType type;
    char *error;
} Node;
typedef struct {
    Node *nodes;
    size_t count, capacity, name_bytes;
} Tree;

static void message(char *out, size_t size, const char *text) {
    if(out && size) snprintf(out,size,"%s",text);
}
static void system_error(char *out,size_t size,const char *action) {
    if(out && size) snprintf(out,size,"%s: %s",action,strerror(errno));
}
static char *copy_string(const char *text) {
    size_t n=strlen(text);
    char *copy=(char *)malloc(n+1);
    if(copy) memcpy(copy,text,n+1);
    return copy;
}
static LE_PathType info_type(const LE_FileInfo *info) {
    switch(info->kind) {
        case LE_FILE_MISSING:return LE_PATH_MISSING;
        case LE_FILE_REGULAR:return LE_PATH_FILE;
        case LE_FILE_DIRECTORY:return LE_PATH_DIRECTORY;
        case LE_FILE_SYMLINK:return LE_PATH_SYMLINK;
        default:return LE_PATH_OTHER;
    }
}
LE_PathType le_path_type(const char *path,char *error,size_t error_size) {
    LE_FileInfo info;
    if(!path || !*path) {message(error,error_size,"Empty path");return LE_PATH_ERROR;}
    /* lstat("link/") follows a link on POSIX. Strip a trailing separator so
     * selecting a link with a slash does not silently turn into traversal. */
    char *trimmed=copy_string(path);
    if(!trimmed) {message(error,error_size,"Out of memory");return LE_PATH_ERROR;}
    size_t n=strlen(trimmed);
    while(n>1 && (trimmed[n-1]=='/'
#ifdef _WIN32
        || trimmed[n-1]=='\\'
#endif
        )) {
#ifdef _WIN32
        if(n==3 && trimmed[1]==':') break; /* Drive root. */
        if(n==7 && (trimmed[0]=='\\'||trimmed[0]=='/') &&
           (trimmed[1]=='\\'||trimmed[1]=='/') &&
           (trimmed[2]=='?'||trimmed[2]=='.') &&
           (trimmed[3]=='\\'||trimmed[3]=='/') && trimmed[5]==':') break;
#endif
        trimmed[--n]=0;
    }
    int rc=le_file_info(trimmed,0,&info);free(trimmed);
    if(rc) {
        system_error(error,error_size,"Inspect path");return LE_PATH_ERROR;
    }
    return info_type(&info);
}
char *le_path_join(const char *base,const char *relative) {
    if(!base || !relative) {errno=EINVAL;return NULL;}
    size_t a=strlen(base), b=strlen(relative);
    int slash=a && base[a-1]!='/'
#ifdef _WIN32
        && base[a-1]!='\\'
        /* "C:" names the current directory on a drive; "C:/" is its root.
         * Inserting '/' into the former changes which tree is compared. */
        && !(a==2 && base[1]==':' &&
             ((base[0]>='A'&&base[0]<='Z')||(base[0]>='a'&&base[0]<='z')))
#endif
        && b;
    if(a>SIZE_MAX-b-2 || a+b+(size_t)slash>LE_DIR_MAX_PATH_BYTES) {
        errno=ENAMETOOLONG;return NULL;
    }
    char *joined=(char *)malloc(a+b+(size_t)slash+1);
    if(!joined) return NULL;
    memcpy(joined,base,a);
    if(slash) joined[a++]='/';
    memcpy(joined+a,relative,b+1);
    return joined;
}

/* Open first, then inspect the open object. O_NONBLOCK prevents FIFO waits;
 * O_NOFOLLOW / FILE_FLAG_OPEN_REPARSE_POINT prevents following final links. */
static FILE *open_regular(const char *path,LE_FileInfo *info,char *error,size_t cap) {
    if(!path || !*path) {message(error,cap,"Empty path");return NULL;}
    LE_FileInfo initial;
    if(le_file_info(path,0,&initial)) {system_error(error,cap,"Inspect file");return NULL;}
    if(initial.kind!=LE_FILE_REGULAR) {
        message(error,cap,initial.kind==LE_FILE_MISSING?"File does not exist":
                "Only regular files can be compared");return NULL;
    }
    FILE *file=NULL;
#ifdef _WIN32
    wchar_t *wide=le_path_wide(path);
    if(!wide) {system_error(error,cap,"Invalid path");return NULL;}
    HANDLE handle=CreateFileW(wide,GENERIC_READ,
        FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,NULL,OPEN_EXISTING,
        FILE_FLAG_OPEN_REPARSE_POINT|FILE_FLAG_SEQUENTIAL_SCAN,NULL);
    free(wide);
    if(handle==INVALID_HANDLE_VALUE) {
        if(error && cap) snprintf(error,cap,"Open failed (Windows error %lu)",
                                 (unsigned long)GetLastError());
        return NULL;
    }
    BY_HANDLE_FILE_INFORMATION facts;
    if(GetFileType(handle)!=FILE_TYPE_DISK || !GetFileInformationByHandle(handle,&facts) ||
       (facts.dwFileAttributes&(FILE_ATTRIBUTE_DIRECTORY|FILE_ATTRIBUTE_REPARSE_POINT))) {
        CloseHandle(handle);message(error,cap,"Only regular files can be compared");return NULL;
    }
    int fd=_open_osfhandle((intptr_t)handle,_O_RDONLY|_O_BINARY);
    if(fd<0) {CloseHandle(handle);system_error(error,cap,"Open stream");return NULL;}
    file=_fdopen(fd,"rb");
    if(!file) {_close(fd);system_error(error,cap,"Open stream");return NULL;}
#else
    int flags=O_RDONLY|O_NONBLOCK;
#ifdef O_NOFOLLOW
    flags|=O_NOFOLLOW;
#endif
    int fd=open(path,flags);
    if(fd<0) {system_error(error,cap,"Open");return NULL;}
    file=fdopen(fd,"rb");
    if(!file) {close(fd);system_error(error,cap,"Open stream");return NULL;}
#endif
    if(le_file_info_stream(file,info) || info->kind!=LE_FILE_REGULAR) {
        fclose(file);message(error,cap,"Only regular files can be compared");return NULL;
    }
    return file;
}
int le_read_file(const char *path,unsigned char **data,size_t *length,
                 char *error,size_t error_size) {
    if(!data || !length) {message(error,error_size,"Invalid output");return -1;}
    *data=NULL;*length=0;
    LE_FileInfo info;
    FILE *file=open_regular(path,&info,error,error_size);
    if(!file) return -1;
    if(info.size>LE_DIFF_MAX_BYTES) {
        fclose(file);message(error,error_size,"File exceeds 128 MiB comparison limit");return -1;
    }
    size_t size=(size_t)info.size;
    unsigned char *bytes=(unsigned char *)malloc(size+1);
    if(!bytes) {fclose(file);message(error,error_size,"Out of memory");return -1;}
    size_t n=fread(bytes,1,size,file);
    int tail=fgetc(file);
    int failed=ferror(file);
    if(fclose(file)) failed=1;
    if(failed || n!=size || tail!=EOF) {
        free(bytes);message(error,error_size,"Read failed or file changed during comparison");return -1;
    }
    bytes[size]=0;*data=bytes;*length=size;return 0;
}

static void tree_free(Tree *tree) {
    for(size_t i=0;i<tree->count;i++) {
        free(tree->nodes[i].relative);free(tree->nodes[i].error);
    }
    free(tree->nodes);memset(tree,0,sizeof(*tree));
}
static int tree_add(Tree *tree,const char *relative,LE_PathType type,const char *error,
                    char *fatal,size_t cap) {
    size_t n=strlen(relative)+1;
    if(tree->count>=LE_DIR_MAX_ENTRIES || n>MAX_NAME_STORAGE-tree->name_bytes) {
        message(fatal,cap,"Directory comparison limit exceeded (200,000 entries / 64 MiB names)");
        return -1;
    }
    if(tree->count==tree->capacity) {
        size_t capacity=tree->capacity?tree->capacity*2:128;
        if(capacity>LE_DIR_MAX_ENTRIES) capacity=LE_DIR_MAX_ENTRIES;
        Node *nodes=(Node *)realloc(tree->nodes,capacity*sizeof(*nodes));
        if(!nodes) {message(fatal,cap,"Out of memory");return -1;}
        tree->nodes=nodes;tree->capacity=capacity;
    }
    Node node={0};node.type=type;node.relative=copy_string(relative);
    if(error && *error) node.error=copy_string(error);
    if(!node.relative || ((error && *error) && !node.error)) {
        free(node.relative);free(node.error);message(fatal,cap,"Out of memory");return -1;
    }
    tree->nodes[tree->count++]=node;tree->name_bytes+=n;return 0;
}
static int node_error(Tree *tree,size_t index,const char *error,char *fatal,size_t cap) {
    char *copy=copy_string(error);
    if(!copy) {message(fatal,cap,"Out of memory");return -1;}
    free(tree->nodes[index].error);tree->nodes[index].error=copy;return 0;
}
static int node_compare(const void *a,const void *b) {
    return strcmp(((const Node *)a)->relative,((const Node *)b)->relative);
}
static int blocked_parent(const Tree *tree,const char *relative,const char **reason) {
    *reason=NULL;
    char *parent=copy_string(relative);
    if(!parent) return -1;
    for(;;) {
        char *slash=strrchr(parent,'/');
        if(slash) *slash=0;
        else parent[0]=0;
        Node key={0};key.relative=parent;
        const Node *node=(const Node *)bsearch(&key,tree->nodes,tree->count,sizeof(Node),node_compare);
        if(node && node->error && (node->type==LE_PATH_DIRECTORY || node->type==LE_PATH_ERROR)) {
            *reason=node->error;break;
        }
        if(!*parent) break;
    }
    free(parent);return 0;
}

#ifndef _WIN32
static LE_PathType mode_type(mode_t mode) {
    if(S_ISREG(mode)) return LE_PATH_FILE;
    if(S_ISDIR(mode)) return LE_PATH_DIRECTORY;
    if(S_ISLNK(mode)) return LE_PATH_SYMLINK;
    return LE_PATH_OTHER;
}
static int scan_posix(Tree *tree,int fd,const char *relative,unsigned depth,size_t parent,
                       char *fatal,size_t cap) {
    DIR *directory=fdopendir(fd);
    if(!directory) {
        char detail[256];system_error(detail,sizeof(detail),"Read directory");close(fd);
        return node_error(tree,parent,detail,fatal,cap);
    }
    int failed=0;
    for(;;) {
        errno=0;
        struct dirent *entry=readdir(directory);
        if(!entry) {
            if(errno) {char detail[256];system_error(detail,sizeof(detail),"Read directory");
                failed=node_error(tree,parent,detail,fatal,cap);}
            break;
        }
        if(!strcmp(entry->d_name,".") || !strcmp(entry->d_name,"..")) continue;
        char *child=le_path_join(relative,entry->d_name);
        if(!child) {message(fatal,cap,"Path exceeds limit or out of memory");failed=-1;break;}
        struct stat info;
        char detail[256]={0};LE_PathType type;
        if(fstatat(dirfd(directory),entry->d_name,&info,AT_SYMLINK_NOFOLLOW)) {
            type=LE_PATH_ERROR;system_error(detail,sizeof(detail),"Inspect entry");
        } else type=mode_type(info.st_mode);
        size_t index=tree->count;
        if(tree_add(tree,child,type,detail,fatal,cap)) {free(child);failed=-1;break;}
        if(type==LE_PATH_DIRECTORY) {
            if(depth>=LE_DIR_MAX_DEPTH) {
                message(fatal,cap,"Directory depth exceeds 128 levels");free(child);failed=-1;break;
            }
            int flags=O_RDONLY|O_NONBLOCK;
#ifdef O_DIRECTORY
            flags|=O_DIRECTORY;
#endif
#ifdef O_NOFOLLOW
            flags|=O_NOFOLLOW;
#endif
            int childfd=openat(dirfd(directory),entry->d_name,flags);
            if(childfd<0) {
                system_error(detail,sizeof(detail),"Open directory");
                failed=node_error(tree,index,detail,fatal,cap);
            } else {
                struct stat opened;
                if(fstat(childfd,&opened) || !S_ISDIR(opened.st_mode)) {
                    close(childfd);failed=node_error(tree,index,"Directory changed during scan",fatal,cap);
                } else failed=scan_posix(tree,childfd,child,depth+1,index,fatal,cap);
            }
        }
        free(child);
        if(failed) break;
    }
    closedir(directory);return failed;
}
#else
static int scan_windows(Tree *tree,const char *root,const char *relative,unsigned depth,
                         size_t parent,char *fatal,size_t cap) {
    char *path=le_path_join(root,relative);
    char *pattern=path?le_path_join(path,"*"):NULL;
    wchar_t *wide=pattern?le_path_wide(pattern):NULL;
    free(pattern);
    if(!wide) {free(path);message(fatal,cap,"Path conversion failed or out of memory");return -1;}
    WIN32_FIND_DATAW data;
    HANDLE search=FindFirstFileW(wide,&data);free(wide);
    if(search==INVALID_HANDLE_VALUE) {
        DWORD code=GetLastError();free(path);
        if(code==ERROR_FILE_NOT_FOUND) return 0; /* Empty directory. */
        char detail[128];snprintf(detail,sizeof(detail),"Read directory failed (Windows error %lu)",(unsigned long)code);
        return node_error(tree,parent,detail,fatal,cap);
    }
    int failed=0;
    for(;;) {
        if(wcscmp(data.cFileName,L".") && wcscmp(data.cFileName,L"..")) {
            char *name=le_wide_utf8(data.cFileName);
            char *child=name?le_path_join(relative,name):NULL;free(name);
            if(!child) {message(fatal,cap,"Path conversion failed or out of memory");failed=-1;break;}
            LE_PathType type=(data.dwFileAttributes&FILE_ATTRIBUTE_REPARSE_POINT)?LE_PATH_SYMLINK:
                (data.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)?LE_PATH_DIRECTORY:LE_PATH_FILE;
            size_t index=tree->count;
            if(tree_add(tree,child,type,NULL,fatal,cap)) {free(child);failed=-1;break;}
            if(type==LE_PATH_DIRECTORY) {
                if(depth>=LE_DIR_MAX_DEPTH) {
                    message(fatal,cap,"Directory depth exceeds 128 levels");free(child);failed=-1;break;
                }
                /* Check again immediately before descent. Reparse points are
                 * represented in the list and never deliberately traversed. */
                char *full=le_path_join(root,child);LE_FileInfo info;
                if(!full) {message(fatal,cap,"Out of memory");failed=-1;}
                else if(le_file_info(full,0,&info) || info.kind!=LE_FILE_DIRECTORY)
                    failed=node_error(tree,index,"Directory changed during scan",fatal,cap);
                else failed=scan_windows(tree,root,child,depth+1,index,fatal,cap);
                free(full);
            }
            free(child);
            if(failed) break;
        }
        if(!FindNextFileW(search,&data)) {
            DWORD code=GetLastError();
            if(code!=ERROR_NO_MORE_FILES) {
                char detail[128];snprintf(detail,sizeof(detail),"Read directory failed (Windows error %lu)",(unsigned long)code);
                failed=node_error(tree,parent,detail,fatal,cap);
            }
            break;
        }
    }
    FindClose(search);free(path);return failed;
}
#endif

static int tree_scan(Tree *tree,const char *root,char *fatal,size_t cap) {
    if(tree_add(tree,"",LE_PATH_DIRECTORY,NULL,fatal,cap)) return -1;
#ifdef _WIN32
    int rc=scan_windows(tree,root,"",0,0,fatal,cap);
#else
    int flags=O_RDONLY|O_NONBLOCK;
#ifdef O_DIRECTORY
    flags|=O_DIRECTORY;
#endif
#ifdef O_NOFOLLOW
    flags|=O_NOFOLLOW;
#endif
    int fd=open(root,flags),rc;
    if(fd<0) {char detail[256];system_error(detail,sizeof(detail),"Open directory");
        rc=node_error(tree,0,detail,fatal,cap);}
    else rc=scan_posix(tree,fd,"",0,0,fatal,cap);
#endif
    if(!rc) qsort(tree->nodes,tree->count,sizeof(Node),node_compare);
    return rc;
}

/* 1 identical, 0 different, -1 unreadable/nonregular. */
static int same_bytes(const char *left,const char *right,char *error,size_t cap) {
    LE_FileInfo li,ri;
    FILE *lf=open_regular(left,&li,error,cap);
    if(!lf) return -1;
    FILE *rf=open_regular(right,&ri,error,cap);
    if(!rf) {fclose(lf);return -1;}
    int same=li.size==ri.size;
    unsigned char a[32768],b[32768];
    while(same) {
        size_t an=fread(a,1,sizeof(a),lf),bn=fread(b,1,sizeof(b),rf);
        if(ferror(lf)||ferror(rf)) {same=-1;message(error,cap,"File read failed");break;}
        if(an!=bn || memcmp(a,b,an)) {same=0;break;}
        if(!an) break;
    }
    if(fclose(lf) && same==1) {same=-1;message(error,cap,"File close failed");}
    if(fclose(rf) && same==1) {same=-1;message(error,cap,"File close failed");}
    return same;
}

static LE_DirStatus compare_files(const char *left,const char *right,
                                  const LE_DiffOptions *options,char *error,size_t cap) {
    int same=same_bytes(left,right,error,cap);
    if(same<0) return LE_DIR_ERROR;
    if(same) return LE_DIR_IDENTICAL;
    unsigned char *lb=NULL,*rb=NULL;size_t ln=0,rn=0;
    LE_DiffText lt={0},rt={0};LE_DirStatus status=LE_DIR_ERROR;
    if(le_read_file(left,&lb,&ln,error,cap) || le_diff_text_parse(&lt,lb,ln,error,cap)) goto done;
    free(lb);lb=NULL;
    if(le_read_file(right,&rb,&rn,error,cap) || le_diff_text_parse(&rt,rb,rn,error,cap)) goto done;
    free(rb);rb=NULL;
    if(lt.binary || rt.binary) status=LE_DIR_BINARY_DIFFERENT;
    else if(le_diff_text_equal(&lt,&rt,options)) status=LE_DIR_IDENTICAL;
    else status=LE_DIR_CHANGED;
done:
    free(lb);free(rb);le_diff_text_free(&lt);le_diff_text_free(&rt);return status;
}
#ifndef _WIN32
static char *read_link(const char *path,char *error,size_t cap) {
    size_t size=256;
    while(size<=LE_DIR_MAX_PATH_BYTES) {
        char *text=(char *)malloc(size+1);
        if(!text) {message(error,cap,"Out of memory");return NULL;}
        ssize_t n=readlink(path,text,size);
        if(n<0) {system_error(error,cap,"Read symlink");free(text);return NULL;}
        if((size_t)n<size) {text[n]=0;return text;}
        free(text);size*=2;
    }
    message(error,cap,"Symlink target exceeds path limit");return NULL;
}
#endif
static LE_DirStatus compare_links(const char *left,const char *right,char *error,size_t cap) {
#ifdef _WIN32
    (void)left;(void)right;
    message(error,cap,"Windows reparse point not followed; target comparison unsupported");
    return LE_DIR_ERROR;
#else
    char *a=read_link(left,error,cap),*b=NULL;
    if(a) b=read_link(right,error,cap);
    LE_DirStatus status=(!a||!b)?LE_DIR_ERROR:
        strcmp(a,b)?LE_DIR_SYMLINK_DIFFERENT:LE_DIR_IDENTICAL;
    free(a);free(b);return status;
#endif
}
static int append_result(LE_DirDiff *out,const Node *left,const Node *right,
                          const char *left_root,const char *right_root,
                          const LE_DiffOptions *options,const char *blocked,
                          char *fatal,size_t cap) {
    const char *relative=left?left->relative:right->relative;
    LE_DirEntry item={0};char error[512]={0};
    item.left_type=left?left->type:LE_PATH_MISSING;
    item.right_type=right?right->type:LE_PATH_MISSING;
    if(blocked) {
        item.status=LE_DIR_ERROR;
        snprintf(error,sizeof(error),"%s parent could not be scanned: %s",left?"Right":"Left",blocked);
    } else if((left && left->error) || (right && right->error)) {
        item.status=LE_DIR_ERROR;
        snprintf(error,sizeof(error),"%s%s%s%s",
            left&&left->error?"left: ":"",left&&left->error?left->error:"",
            right&&right->error?(left&&left->error?"; right: ":"right: "):"",
            right&&right->error?right->error:"");
    } else if((left && left->type==LE_PATH_OTHER) || (right && right->type==LE_PATH_OTHER)) {
        item.status=LE_DIR_ERROR;message(error,sizeof(error),"Special entry (FIFO/device/socket) not opened");
    } else if(!left) item.status=LE_DIR_RIGHT_ONLY;
    else if(!right) item.status=LE_DIR_LEFT_ONLY;
    else if(left->type!=right->type) item.status=LE_DIR_TYPE_MISMATCH;
    else if(left->type==LE_PATH_DIRECTORY) item.status=LE_DIR_IDENTICAL;
    else {
        char *lp=le_path_join(left_root,relative),*rp=le_path_join(right_root,relative);
        if(!lp || !rp) {free(lp);free(rp);message(fatal,cap,"Path exceeds limit or out of memory");return -1;}
        if(left->type==LE_PATH_FILE) item.status=compare_files(lp,rp,options,error,sizeof(error));
        else if(left->type==LE_PATH_SYMLINK) item.status=compare_links(lp,rp,error,sizeof(error));
        else {item.status=LE_DIR_ERROR;message(error,sizeof(error),"Entry unavailable during comparison");}
        free(lp);free(rp);
    }
    if(!*relative && item.status==LE_DIR_IDENTICAL) return 0;
    item.relative_path=copy_string(*relative?relative:".");
    if(error[0]) item.message=copy_string(error);
    if(!item.relative_path || (error[0] && !item.message)) {
        free(item.relative_path);free(item.message);message(fatal,cap,"Out of memory");return -1;
    }
    out->entries[out->count++]=item;
    if(item.status==LE_DIR_ERROR) out->errors++;
    else if(item.status!=LE_DIR_IDENTICAL) out->differences++;
    return 0;
}
int le_dir_compare(const char *left_root,const char *right_root,
                   const LE_DiffOptions *options,LE_DirDiff *out,
                   char *error,size_t cap) {
    if(!out || !left_root || !right_root) {message(error,cap,"Invalid directory comparison");return -1;}
    memset(out,0,sizeof(*out));
    LE_PathType l=le_path_type(left_root,error,cap),r=le_path_type(right_root,error,cap);
    if(l==LE_PATH_ERROR || r==LE_PATH_ERROR) return -1;
    if(l!=LE_PATH_DIRECTORY || r!=LE_PATH_DIRECTORY) {
        message(error,cap,"Both directory roots must be existing directories, not symlinks");return -1;
    }
    Tree left={0},right={0};int failed=-1;
    if(tree_scan(&left,left_root,error,cap) || tree_scan(&right,right_root,error,cap)) goto done;
    if(left.count>LE_DIR_MAX_ENTRIES-right.count) {
        message(error,cap,"Directory comparison exceeds 200,000 total scanned entries");goto done;
    }
    size_t capacity=left.count+right.count;
    out->entries=(LE_DirEntry *)calloc(capacity?capacity:1,sizeof(*out->entries));
    if(!out->entries) {message(error,cap,"Out of memory");goto done;}
    size_t a=0,b=0;
    while(a<left.count || b<right.count) {
        const Node *ln=a<left.count?&left.nodes[a]:NULL;
        const Node *rn=b<right.count?&right.nodes[b]:NULL;
        int order=!ln?1:!rn?-1:strcmp(ln->relative,rn->relative);
        const char *blocked=NULL;
        if((order<0 && blocked_parent(&right,ln->relative,&blocked)) ||
           (order>0 && blocked_parent(&left,rn->relative,&blocked))) {
            message(error,cap,"Out of memory");goto done;
        }
        if(append_result(out,order<=0?ln:NULL,order>=0?rn:NULL,
                         left_root,right_root,options,blocked,error,cap)) goto done;
        if(order<=0) a++;
        if(order>=0) b++;
    }
    failed=0;
done:
    tree_free(&left);tree_free(&right);
    if(failed) le_dir_free(out);
    return failed;
}
void le_dir_free(LE_DirDiff *out) {
    if(!out) return;
    for(size_t i=0;i<out->count;i++) {free(out->entries[i].relative_path);free(out->entries[i].message);}
    free(out->entries);memset(out,0,sizeof(*out));
}
const char *le_dir_status_name(LE_DirStatus status) {
    switch(status) {
        case LE_DIR_IDENTICAL:return "identical";
        case LE_DIR_CHANGED:return "changed";
        case LE_DIR_LEFT_ONLY:return "left-only";
        case LE_DIR_RIGHT_ONLY:return "right-only";
        case LE_DIR_TYPE_MISMATCH:return "type-mismatch";
        case LE_DIR_BINARY_DIFFERENT:return "binary-different";
        case LE_DIR_SYMLINK_DIFFERENT:return "symlink-different";
        default:return "error";
    }
}
