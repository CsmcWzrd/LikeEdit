#define _XOPEN_SOURCE 700
#define _POSIX_C_SOURCE 200809L
#include "history.h"
#include "platform.h"
#include <errno.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <time.h>
#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <direct.h>
#include <io.h>
#else
#include <dirent.h>
#include <fcntl.h>
#include <sys/stat.h>
#include <sys/wait.h>
#include <unistd.h>
#endif

static unsigned long checks;
static char error[512];
#define CHECK(x) do { checks++; if(!(x)) { \
    fprintf(stderr,"FAIL %s:%d: %s; history: %s\n",__FILE__,__LINE__,#x,error);exit(1); \
} } while(0)
static char *join_path(const char *a,const char *b) {
    size_t n=strlen(a)+strlen(b)+2;char *p=(char *)malloc(n);CHECK(p!=NULL);
    snprintf(p,n,"%s/%s",a,b);return p;
}
static void mkdir_private(const char *path) {
#ifdef _WIN32
    wchar_t *w=le_path_wide(path);CHECK(w!=NULL);CHECK(CreateDirectoryW(w,NULL));free(w);
#else
    CHECK(mkdir(path,0700)==0);
#endif
}
static void write_bytes(const char *path,const void *data,size_t size) {
    FILE *f=le_fopen_utf8(path,"wb");CHECK(f!=NULL);
#ifndef _WIN32
    CHECK(fchmod(fileno(f),0600)==0);
#endif
    CHECK(fwrite(data,1,size,f)==size);CHECK(fclose(f)==0);
}
static unsigned char *read_bytes(const char *path,size_t *size) {
    FILE *f=le_fopen_utf8(path,"rb");CHECK(f!=NULL);
    CHECK(fseek(f,0,SEEK_END)==0);long n=ftell(f);CHECK(n>=0);CHECK(fseek(f,0,SEEK_SET)==0);
    unsigned char *bytes=(unsigned char *)malloc((size_t)n+1);CHECK(bytes!=NULL);
    CHECK(fread(bytes,1,(size_t)n,f)==(size_t)n);CHECK(fclose(f)==0);
    *size=(size_t)n;return bytes;
}
static int contains(const LE_History *h,const char *path) {
    for(size_t i=0;i<h->count;i++)if(!strcmp(h->entries[i].path,path))return 1;
    return 0;
}
static char *canonical(const char *path) {
    char *out=NULL;CHECK(le_history_canonicalize(path,&out,error,sizeof(error))==0);CHECK(out!=NULL);return out;
}
static char *temp_directory(void) {
#ifdef _WIN32
    wchar_t parent[MAX_PATH+1],name[MAX_PATH+1];
    CHECK(GetTempPathW(MAX_PATH,parent)>0);CHECK(GetTempFileNameW(parent,L"leh",0,name));
    CHECK(DeleteFileW(name));CHECK(CreateDirectoryW(name,NULL));
    char *p=le_wide_utf8(name);CHECK(p!=NULL);return p;
#else
    char name[]="/tmp/likeedit-history-XXXXXX";CHECK(mkdtemp(name)!=NULL);
    char *p=(char *)malloc(sizeof(name));CHECK(p!=NULL);memcpy(p,name,sizeof(name));return p;
#endif
}
static void cleanup(const char *path) {
#ifdef _WIN32
    char *glob=join_path(path,"*");wchar_t *wg=le_path_wide(glob);CHECK(wg!=NULL);free(glob);
    WIN32_FIND_DATAW entry;HANDLE find=FindFirstFileW(wg,&entry);free(wg);
    if(find!=INVALID_HANDLE_VALUE) {
        do {
            if(!wcscmp(entry.cFileName,L".")||!wcscmp(entry.cFileName,L".."))continue;
            char *name=le_wide_utf8(entry.cFileName);CHECK(name!=NULL);char *full=join_path(path,name);free(name);
            if(entry.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)cleanup(full);
            else CHECK(le_remove_file(full)==0);
            free(full);
        }while(FindNextFileW(find,&entry));
        FindClose(find);
    }
    wchar_t *w=le_path_wide(path);CHECK(w!=NULL);CHECK(RemoveDirectoryW(w));free(w);
#else
    DIR *dir=opendir(path);CHECK(dir!=NULL);struct dirent *entry;
    while((entry=readdir(dir))!=NULL) {
        if(!strcmp(entry->d_name,".")||!strcmp(entry->d_name,".."))continue;
        char *full=join_path(path,entry->d_name);struct stat st;CHECK(lstat(full,&st)==0);
        if(S_ISDIR(st.st_mode))cleanup(full);else CHECK(unlink(full)==0);
        free(full);
    }
    CHECK(closedir(dir)==0);CHECK(rmdir(path)==0);
#endif
}
static void capacity_test(const char *directory) {
    LE_History h={0};char relative[64];
    for(size_t i=0;i<=LE_HISTORY_MAX_ENTRIES;i++) {
        snprintf(relative,sizeof(relative),"memory-%05zu.c",i);char *path=join_path(directory,relative);
#ifdef _WIN32
        /* Windows temp paths are absolute. Normalize separators for the
           memory-only API's deliberately simple synthetic path generation. */
        for(char *p=path;*p;p++)if(*p=='/')*p='\\';
#endif
        CHECK(le_history_insert(&h,path,(uint64_t)i,error,sizeof(error))==0);free(path);
    }
    CHECK(h.count==8192);
    CHECK(strstr(h.entries[0].path,"memory-08192.c")!=NULL);
    CHECK(strstr(h.entries[h.count-1].path,"memory-00001.c")!=NULL);
    char *evicted=join_path(directory,"memory-00000.c");
#ifdef _WIN32
    for(char *p=evicted;*p;p++)if(*p=='/')*p='\\';
#endif
    CHECK(!contains(&h,evicted));free(evicted);
    char *again=join_path(directory,"memory-05000.c");
#ifdef _WIN32
    for(char *p=again;*p;p++)if(*p=='/')*p='\\';
#endif
    CHECK(le_history_insert(&h,again,UINT64_C(123456),error,sizeof(error))==0);
    CHECK(h.count==8192&&!strcmp(h.entries[0].path,again)&&h.entries[0].last_opened==123456);
    size_t appearances=0;for(size_t i=0;i<h.count;i++)appearances+=!strcmp(h.entries[i].path,again);
    CHECK(appearances==1);free(again);
    CHECK(le_history_insert(&h,"relative.c",0,error,sizeof(error))!=0&&h.count==8192);
    FILE *snapshot=tmpfile();CHECK(snapshot!=NULL);
    CHECK(le_history_write_snapshot(snapshot,&h,error,sizeof(error))==0);CHECK(fclose(snapshot)==0);
    le_history_free(&h);CHECK(h.count==0&&h.entries==NULL);
}
static void persistence_test(const char *directory,const char *store,const char *a,const char *b) {
    LE_History h={0};char *ca=canonical(a),*cb=canonical(b);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==0);
    CHECK(le_history_record(store,a,error,sizeof(error))==0);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==1&&!strcmp(h.entries[0].path,ca));
    CHECK(h.entries[0].last_opened>0&&h.entries[0].last_opened<=(uint64_t)time(NULL));
    CHECK(le_history_record(store,b,error,sizeof(error))==0);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==2&&!strcmp(h.entries[0].path,cb));
    CHECK(le_history_record(store,a,error,sizeof(error))==0);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==2&&!strcmp(h.entries[0].path,ca));
#ifndef _WIN32
    char cwd[32769];CHECK(getcwd(cwd,sizeof(cwd))!=NULL);CHECK(chdir(directory)==0);
    CHECK(le_history_record(store,"./sub/../first.c",error,sizeof(error))==0);
    CHECK(chdir(cwd)==0);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==2&&!strcmp(h.entries[0].path,ca));
    char *alias=join_path(directory,"alias.c");CHECK(symlink(a,alias)==0);
    CHECK(le_history_record(store,alias,error,sizeof(error))==0);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==2&&!strcmp(h.entries[0].path,ca));free(alias);
    struct stat st;CHECK(stat(store,&st)==0&&(st.st_mode&0777)==0600);
#endif
    CHECK(le_history_record(store,directory,error,sizeof(error))!=0);
    char *missing=join_path(directory,"never-created.c");CHECK(le_history_record(store,missing,error,sizeof(error))!=0);free(missing);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==2);
    /* A GUI snapshot and a store have exactly the same interoperable format. */
    char *snapshot_path=join_path(directory,"snapshot.v1");FILE *snapshot=le_fopen_utf8(snapshot_path,"wb");CHECK(snapshot!=NULL);
#ifndef _WIN32
    CHECK(fchmod(fileno(snapshot),0600)==0);
#endif
    CHECK(le_history_write_snapshot(snapshot,&h,error,sizeof(error))==0);CHECK(fclose(snapshot)==0);
    LE_History snapshot_history={0};CHECK(le_history_load(&snapshot_history,snapshot_path,error,sizeof(error))==0);
    CHECK(snapshot_history.count==h.count&&!strcmp(snapshot_history.entries[1].path,h.entries[1].path));
    CHECK(snapshot_history.entries[1].last_opened==h.entries[1].last_opened);
    le_history_free(&snapshot_history);free(snapshot_path);
    CHECK(le_history_clear(store,error,sizeof(error))==0);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==0);
    size_t size=0;unsigned char *bytes=read_bytes(store,&size);CHECK(size==28);free(bytes);
    CHECK(le_history_record(store,b,error,sizeof(error))==0);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==1&&!strcmp(h.entries[0].path,cb));
    le_history_free(&h);free(ca);free(cb);
}
static uint32_t crc_bytes(const unsigned char *p,size_t n) {
    uint32_t crc=UINT32_MAX;
    for(size_t i=0;i<n;i++) {
        crc^=p[i];
        for(unsigned bit=0;bit<8;bit++)crc=(crc&1)?(crc>>1)^UINT32_C(0xedb88320):crc>>1;
    }
    return crc^UINT32_MAX;
}
static void put32(unsigned char *p,uint32_t n){for(unsigned i=0;i<4;i++)p[i]=(unsigned char)(n>>(8*i));}
static void put64(unsigned char *p,uint64_t n){for(unsigned i=0;i<8;i++)p[i]=(unsigned char)(n>>(8*i));}
static void fix_crc(unsigned char *p,size_t n){put32(p+n-4,crc_bytes(p,n-4));}
static void corrupt_test(const char *store,const char *file) {
    CHECK(le_history_clear(store,error,sizeof(error))==0);
    CHECK(le_history_record(store,file,error,sizeof(error))==0);
    size_t length=0;unsigned char *original=read_bytes(store,&length);CHECK(length>40);
    LE_History h={0};CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==1);
    char *retained=(char *)malloc(strlen(h.entries[0].path)+1);CHECK(retained!=NULL);strcpy(retained,h.entries[0].path);
    for(size_t cut=0;cut<29;cut++) {
        write_bytes(store,original,cut);
        CHECK(le_history_load(&h,store,error,sizeof(error))!=0&&h.count==1&&!strcmp(h.entries[0].path,retained));
    }
    unsigned char *corrupt=(unsigned char *)malloc(length);CHECK(corrupt!=NULL);memcpy(corrupt,original,length);
    corrupt[36]^=0x40;write_bytes(store,corrupt,length);
    CHECK(le_history_record(store,file,error,sizeof(error))!=0);
    size_t now_length=0;unsigned char *after=read_bytes(store,&now_length);
    CHECK(now_length==length&&!memcmp(after,corrupt,length));free(after);
    /* Explicit clear is the documented recovery for malformed or truncated data. */
    CHECK(le_history_clear(store,error,sizeof(error))==0);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==0);
    memcpy(corrupt,original,length);put32(corrupt+12,8193);fix_crc(corrupt,length);write_bytes(store,corrupt,length);
    CHECK(le_history_load(&h,store,error,sizeof(error))!=0&&h.count==0);
    memcpy(corrupt,original,length);put32(corrupt+24,UINT32_MAX);fix_crc(corrupt,length);write_bytes(store,corrupt,length);
    CHECK(le_history_load(&h,store,error,sizeof(error))!=0);
    memcpy(corrupt,original,length);corrupt[36]='.';fix_crc(corrupt,length);write_bytes(store,corrupt,length);
    CHECK(le_history_load(&h,store,error,sizeof(error))!=0);
    memcpy(corrupt,original,length);corrupt[36]=0xff;fix_crc(corrupt,length);write_bytes(store,corrupt,length);
    CHECK(le_history_load(&h,store,error,sizeof(error))!=0);
    memcpy(corrupt,original,length);corrupt[36]=0;fix_crc(corrupt,length);write_bytes(store,corrupt,length);
    CHECK(le_history_load(&h,store,error,sizeof(error))!=0);
    memcpy(corrupt,original,length);put32(corrupt+8,2);fix_crc(corrupt,length);write_bytes(store,corrupt,length);
    CHECK(le_history_load(&h,store,error,sizeof(error))!=0);
    size_t entry_size=length-28,duplicate_size=24+2*entry_size+4;
    unsigned char *duplicate=(unsigned char *)malloc(duplicate_size);CHECK(duplicate!=NULL);
    memcpy(duplicate,original,24);put32(duplicate+12,2);put64(duplicate+16,2*entry_size);
    memcpy(duplicate+24,original+24,entry_size);memcpy(duplicate+24+entry_size,original+24,entry_size);
    fix_crc(duplicate,duplicate_size);write_bytes(store,duplicate,duplicate_size);
    CHECK(le_history_load(&h,store,error,sizeof(error))!=0);free(duplicate);
#ifndef _WIN32
    int fd=open(store,O_WRONLY);CHECK(fd>=0);CHECK(ftruncate(fd,(off_t)LE_HISTORY_MAX_STORE_BYTES+1)==0);CHECK(close(fd)==0);
    CHECK(le_history_load(&h,store,error,sizeof(error))!=0);
    CHECK(le_history_clear(store,error,sizeof(error))==0);
    CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==0);
#endif
    CHECK(le_history_clear(store,error,sizeof(error))==0);
    write_bytes(store,original,length);CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==1);
    le_history_free(&h);free(retained);free(corrupt);free(original);
}
#ifndef _WIN32
static void safety_test(const char *directory,const char *file) {
    char *victim=join_path(directory,"untouched.txt");write_bytes(victim,"untouched",9);
    char *linked=join_path(directory,"linked.v1");CHECK(symlink(victim,linked)==0);
    LE_History h={0};CHECK(le_history_load(&h,linked,error,sizeof(error))!=0);
    CHECK(le_history_record(linked,file,error,sizeof(error))!=0);
    CHECK(le_history_clear(linked,error,sizeof(error))!=0);
    size_t n;unsigned char *raw=read_bytes(victim,&n);CHECK(n==9&&!memcmp(raw,"untouched",9));free(raw);
    char *hard=join_path(directory,"hard.v1");CHECK(link(victim,hard)==0);
    CHECK(le_history_clear(hard,error,sizeof(error))!=0);
    char *fifo=join_path(directory,"pipe.v1");CHECK(mkfifo(fifo,0600)==0);
    CHECK(le_history_load(&h,fifo,error,sizeof(error))!=0);
    CHECK(le_history_clear(fifo,error,sizeof(error))!=0);
    char *lock_store=join_path(directory,"bad-lock.v1"),*lock=join_path(directory,"bad-lock.v1.lock");
    CHECK(symlink(victim,lock)==0);CHECK(le_history_record(lock_store,file,error,sizeof(error))!=0);
    char *public_store=join_path(directory,"public.v1");write_bytes(public_store,"bad",3);CHECK(chmod(public_store,0644)==0);
    CHECK(le_history_load(&h,public_store,error,sizeof(error))!=0);CHECK(le_history_record(public_store,file,error,sizeof(error))!=0);
    CHECK(le_history_clear(public_store,error,sizeof(error))==0);
    struct stat reset_mode;CHECK(stat(public_store,&reset_mode)==0&&(reset_mode.st_mode&0777)==0600);
    char *public_dir=join_path(directory,"public-dir");mkdir_private(public_dir);CHECK(chmod(public_dir,0777)==0);
    char *unsafe=join_path(public_dir,"history.v1");CHECK(le_history_record(unsafe,file,error,sizeof(error))!=0);
    CHECK(chmod(public_dir,0700)==0);
    free(victim);free(linked);free(hard);free(fifo);free(lock_store);free(lock);free(public_store);free(public_dir);free(unsafe);
}
static void child_record(const char *store,char **files,size_t start,size_t count,int gate) {
    char byte;ssize_t got;
    do{got=read(gate,&byte,1);}while(got<0&&errno==EINTR);
    close(gate);if(got!=1)_exit(2);
    char child_error[512];
    for(size_t i=0;i<count;i++)if(le_history_record(store,files[start+i],child_error,sizeof(child_error))) {
        fprintf(stderr,"Child history record failed: %s\n",child_error);_exit(3);
    }
    _exit(0);
}
static void collect(pid_t *children,size_t count) {
    for(size_t i=0;i<count;i++) {
        int status=0;pid_t done;
        do{done=waitpid(children[i],&status,0);}while(done<0&&errno==EINTR);
        CHECK(done==children[i]&&WIFEXITED(status)&&WEXITSTATUS(status)==0);
    }
}
static void concurrent_test(const char *directory,const char *store,const char *old_file) {
    enum {WORKERS=8,PER_WORKER=12,N=WORKERS*PER_WORKER};
    char *files[N];
    for(size_t i=0;i<N;i++) {char name[64];snprintf(name,sizeof(name),"concurrent-%03zu.c",i);files[i]=join_path(directory,name);write_bytes(files[i],"x",1);}
    CHECK(le_history_clear(store,error,sizeof(error))==0);
    int gate[2];CHECK(pipe(gate)==0);pid_t children[WORKERS+1];
    for(size_t i=0;i<WORKERS;i++) {
        children[i]=fork();CHECK(children[i]>=0);
        if(children[i]==0){close(gate[1]);child_record(store,files,i*PER_WORKER,PER_WORKER,gate[0]);}
    }
    close(gate[0]);CHECK(write(gate[1],"12345678",WORKERS)==WORKERS);CHECK(close(gate[1])==0);collect(children,WORKERS);
    LE_History h={0};CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count==N);
    for(size_t i=0;i<N;i++){char *c=canonical(files[i]);CHECK(contains(&h,c));free(c);}
    le_history_free(&h);
    /* A concurrent clear is a linearization point: earlier opens disappear;
       later opens may reappear, but a stale pre-clear entry must never return. */
    for(unsigned round=0;round<3;round++) {
        CHECK(le_history_clear(store,error,sizeof(error))==0);CHECK(le_history_record(store,old_file,error,sizeof(error))==0);
        CHECK(pipe(gate)==0);
        for(size_t i=0;i<WORKERS;i++) {
            children[i]=fork();CHECK(children[i]>=0);
            if(children[i]==0){close(gate[1]);child_record(store,files,i,1,gate[0]);}
        }
        children[WORKERS]=fork();CHECK(children[WORKERS]>=0);
        if(children[WORKERS]==0) {
            close(gate[1]);char byte;ssize_t got;
            do{got=read(gate[0],&byte,1);}while(got<0&&errno==EINTR);
            close(gate[0]);if(got!=1)_exit(4);
            char child_error[256];_exit(le_history_clear(store,child_error,sizeof(child_error))?5:0);
        }
        close(gate[0]);CHECK(write(gate[1],"123456789",WORKERS+1)==WORKERS+1);CHECK(close(gate[1])==0);collect(children,WORKERS+1);
        CHECK(le_history_load(&h,store,error,sizeof(error))==0&&h.count<=WORKERS);
        char *old=canonical(old_file);CHECK(!contains(&h,old));free(old);le_history_free(&h);
    }
    for(size_t i=0;i<N;i++)free(files[i]);
}
static void environment_test(const char *directory,const char *file) {
    const char *prior=getenv("LIKEEDIT_HISTORY_FILE");char *saved=prior?strdup(prior):NULL;
    char *store=join_path(directory,"override/nested/history.v1");CHECK(setenv("LIKEEDIT_HISTORY_FILE",store,1)==0);
    char *resolved=NULL;CHECK(le_history_default_path(&resolved,error,sizeof(error))==0&&!strcmp(resolved,store));free(resolved);
    CHECK(le_history_record(NULL,file,error,sizeof(error))==0);
    LE_History h={0};CHECK(le_history_load(&h,NULL,error,sizeof(error))==0&&h.count==1);
    CHECK(le_history_clear(NULL,error,sizeof(error))==0);CHECK(le_history_load(&h,NULL,error,sizeof(error))==0&&h.count==0);
    struct stat st;char *private_dir=join_path(directory,"override/nested");CHECK(stat(private_dir,&st)==0&&(st.st_mode&0777)==0700);
    free(private_dir);le_history_free(&h);
    char cwd[32769];CHECK(getcwd(cwd,sizeof(cwd))!=NULL);CHECK(chdir(directory)==0);
    CHECK(setenv("LIKEEDIT_HISTORY_FILE","override/../relative.v1",1)==0);
    CHECK(le_history_default_path(&resolved,error,sizeof(error))==0);
    char *relative=join_path(directory,"relative.v1");CHECK(!strcmp(relative,resolved));free(relative);free(resolved);
    CHECK(chdir(cwd)==0);
    if(saved){CHECK(setenv("LIKEEDIT_HISTORY_FILE",saved,1)==0);free(saved);}else CHECK(unsetenv("LIKEEDIT_HISTORY_FILE")==0);
    free(store);
}
#endif
int main(void) {
    char *directory=temp_directory(),*store=join_path(directory,"history.v1");
    char *a=join_path(directory,"first.c"),*b=join_path(directory,"Unicode-\xce\xb2 space.c");
    char *sub=join_path(directory,"sub");mkdir_private(sub);free(sub);
    write_bytes(a,"int first;\n",11);write_bytes(b,"int second;\n",12);
    capacity_test(directory);persistence_test(directory,store,a,b);corrupt_test(store,a);
#ifndef _WIN32
    char *controls=join_path(directory,"tab\tnewline\nsource.c");write_bytes(controls,"x",1);
    CHECK(le_history_record(store,controls,error,sizeof(error))==0);
    LE_History h={0};CHECK(le_history_load(&h,store,error,sizeof(error))==0);
    CHECK(!strcmp(h.entries[0].path,controls));le_history_free(&h);free(controls);
    safety_test(directory,a);concurrent_test(directory,store,a);environment_test(directory,a);
#else
    puts("POSIX process-lock and control-character pathname checks require a POSIX runner.");
#endif
    cleanup(directory);free(a);free(b);free(store);free(directory);
    printf("LikeEditHistoryTests passed %lu checks\n",checks);return 0;
}
