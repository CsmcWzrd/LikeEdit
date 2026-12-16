#define _POSIX_C_SOURCE 200809L
#include "diff_dir.h"
#include "platform.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#ifdef _WIN32
#include <windows.h>
#include <io.h>
#else
#include <fcntl.h>
#include <sys/stat.h>
#include <unistd.h>
#endif

static int checks;
#define CHECK(x) do {checks++;if(!(x)) {fprintf(stderr,"FAIL %s:%d: %s\n",__FILE__,__LINE__,#x);exit(1);}} while(0)
static char *created[1024];
static int is_dir[1024];
static size_t created_count;

static void remember(char *path,int directory) {
    CHECK(created_count<1024);
    created[created_count]=path;is_dir[created_count++]=directory;
}
static void make_dir_path(const char *path) {
#ifdef _WIN32
    wchar_t *wide=le_path_wide(path);CHECK(wide!=NULL);
    CHECK(CreateDirectoryW(wide,NULL)!=0);free(wide);
#else
    CHECK(mkdir(path,0700)==0);
#endif
}
static void remove_dir_path(const char *path) {
#ifdef _WIN32
    wchar_t *wide=le_path_wide(path);CHECK(wide!=NULL);
    CHECK(RemoveDirectoryW(wide)!=0);free(wide);
#else
    CHECK(rmdir(path)==0);
#endif
}
static char *temp_dir(void) {
#ifdef _WIN32
    wchar_t folder[MAX_PATH+1],name[MAX_PATH+1];
    DWORD temp_length=GetTempPathW(MAX_PATH,folder);
    CHECK(temp_length>0 && temp_length<MAX_PATH);
    CHECK(GetTempFileNameW(folder,L"led",0,name)!=0);
    CHECK(DeleteFileW(name)!=0);CHECK(CreateDirectoryW(name,NULL)!=0);
    char *path=le_wide_utf8(name);CHECK(path!=NULL);return path;
#else
    char *path=(char *)malloc(64);CHECK(path!=NULL);
    strcpy(path,"/tmp/likeedit-dir-XXXXXX");CHECK(mkdtemp(path)!=NULL);return path;
#endif
}
static char *directory(const char *root,const char *name) {
    char *path=le_path_join(root,name);CHECK(path!=NULL);
    make_dir_path(path);remember(path,1);return path;
}
static char *write_bytes(const char *root,const char *name,const void *data,size_t length) {
    char *path=le_path_join(root,name);CHECK(path!=NULL);
    FILE *file=le_fopen_utf8(path,"wb");CHECK(file!=NULL);
    CHECK(fwrite(data,1,length,file)==length);CHECK(fclose(file)==0);
    remember(path,0);return path;
}
static char *write_text(const char *root,const char *name,const char *data) {
    return write_bytes(root,name,data,strlen(data));
}
static const LE_DirEntry *entry(const LE_DirDiff *diff,const char *name) {
    for(size_t i=0;i<diff->count;i++) if(!strcmp(diff->entries[i].relative_path,name)) return &diff->entries[i];
    return NULL;
}
static void expect(const LE_DirDiff *diff,const char *name,LE_DirStatus status) {
    const LE_DirEntry *item=entry(diff,name);CHECK(item!=NULL);CHECK(item->status==status);
}
#ifndef _WIN32
static char *link_to(const char *root,const char *name,const char *target) {
    char *path=le_path_join(root,name);CHECK(path!=NULL);
    CHECK(symlink(target,path)==0);remember(path,0);return path;
}
#endif
int main(void) {
    char error[512]={0};
#ifdef _WIN32
    char *drive_relative=le_path_join("C:","child.c");CHECK(drive_relative!=NULL);
    CHECK(strcmp(drive_relative,"C:child.c")==0);free(drive_relative);
    char *drive_root=le_path_join("C:/","child.c");CHECK(drive_root!=NULL);
    CHECK(strcmp(drive_root,"C:/child.c")==0);free(drive_root);
#endif
    char *root=temp_dir();remember(root,1);
#ifdef _WIN32
    if(strlen(root)>2 && root[1]==':') {
        char extended_root[]="\\\\?\\C:\\";extended_root[4]=root[0];
        CHECK(le_path_type(extended_root,error,sizeof(error))==LE_PATH_DIRECTORY);
    }
#endif
    char *left=directory(root,"left"),*right=directory(root,"right");
    char *same=write_text(left,"same.txt","same\n");write_text(right,"same.txt","same\n");
    write_text(left,"modified.c","int x = 1;\n");write_text(right,"modified.c","int x = 2;\n");
    write_text(left,"left only.txt","gone\n");write_text(right,"right only.txt","new\n");
    char *ld=directory(left,"nested"),*rd=directory(right,"nested");
    write_text(ld,"child.c","old\n");write_text(rd,"child.c","new\n");
    write_text(left,".hidden","a");write_text(right,".hidden","b");
    directory(left,"empty-left");directory(left,"empty-both");directory(right,"empty-both");
    write_text(left,"type-conflict","text");rd=directory(right,"type-conflict");write_text(rd,"child","child");
    write_bytes(left,"binary.dat","a\0b",3);write_bytes(right,"binary.dat","a\0c",3);
    write_bytes(left,"invalid.dat","\xff",1);write_bytes(right,"invalid.dat","\xfe",1);
    write_text(left,"options.c","Alpha\t X\r\n");write_text(right,"options.c","alphaX\n");
    write_text(left,"final-newline","x\n");write_text(right,"final-newline","x");
    write_text(left,"unicode-\xe2\x82\xac.txt","utf8 \xe2\x82\xac\n");
    write_text(right,"unicode-\xe2\x82\xac.txt","utf8 \xe2\x82\xac\n");
#ifndef _WIN32
    link_to(left,"link-same","missing-target");link_to(right,"link-same","missing-target");
    link_to(left,"link-changed","target-a");link_to(right,"link-changed","target-b");
    link_to(left,"cycle",".");link_to(right,"cycle",".");
    char *fifo=le_path_join(left,"pipe");CHECK(fifo!=NULL);CHECK(mkfifo(fifo,0600)==0);remember(fifo,0);
#endif
    LE_DirDiff diff={0};LE_DiffOptions options={0};
    CHECK(le_dir_compare(left,right,&options,&diff,error,sizeof(error))==0);
    expect(&diff,"same.txt",LE_DIR_IDENTICAL);
    expect(&diff,"modified.c",LE_DIR_CHANGED);
    expect(&diff,"left only.txt",LE_DIR_LEFT_ONLY);
    expect(&diff,"right only.txt",LE_DIR_RIGHT_ONLY);
    expect(&diff,"nested",LE_DIR_IDENTICAL);
    expect(&diff,"nested/child.c",LE_DIR_CHANGED);
    expect(&diff,".hidden",LE_DIR_CHANGED);
    expect(&diff,"empty-left",LE_DIR_LEFT_ONLY);
    expect(&diff,"empty-both",LE_DIR_IDENTICAL);
    expect(&diff,"type-conflict",LE_DIR_TYPE_MISMATCH);
    expect(&diff,"type-conflict/child",LE_DIR_RIGHT_ONLY);
    expect(&diff,"binary.dat",LE_DIR_BINARY_DIFFERENT);
    expect(&diff,"invalid.dat",LE_DIR_BINARY_DIFFERENT);
    expect(&diff,"options.c",LE_DIR_CHANGED);
    expect(&diff,"final-newline",LE_DIR_CHANGED);
    expect(&diff,"unicode-\xe2\x82\xac.txt",LE_DIR_IDENTICAL);
    size_t differences=0,errors=0;
    for(size_t i=0;i<diff.count;i++) {
        if(i) CHECK(strcmp(diff.entries[i-1].relative_path,diff.entries[i].relative_path)<0);
        if(diff.entries[i].status==LE_DIR_ERROR) errors++;
        else if(diff.entries[i].status!=LE_DIR_IDENTICAL) differences++;
    }
    CHECK(diff.differences==differences && diff.errors==errors);
#ifndef _WIN32
    expect(&diff,"link-same",LE_DIR_IDENTICAL);
    expect(&diff,"link-changed",LE_DIR_SYMLINK_DIFFERENT);
    expect(&diff,"cycle",LE_DIR_IDENTICAL);
    expect(&diff,"pipe",LE_DIR_ERROR);CHECK(diff.errors==1);
#else
    CHECK(diff.errors==0);
#endif
    le_dir_free(&diff);CHECK(diff.entries==NULL && diff.count==0);
    options.ignore_eol=options.ignore_space=options.ignore_case=1;
    CHECK(le_dir_compare(left,right,&options,&diff,error,sizeof(error))==0);
    expect(&diff,"options.c",LE_DIR_IDENTICAL);
    expect(&diff,"final-newline",LE_DIR_CHANGED);
    le_dir_free(&diff);
    unsigned char *bytes=NULL;size_t length=0;
    CHECK(le_read_file(same,&bytes,&length,error,sizeof(error))==0);
    CHECK(length==5 && memcmp(bytes,"same\n",5)==0 && bytes[length]==0);free(bytes);
    char *missing=le_path_join(root,"does-not-exist");CHECK(missing!=NULL);
    CHECK(le_path_type(missing,error,sizeof(error))==LE_PATH_MISSING);
    CHECK(le_read_file(missing,&bytes,&length,error,sizeof(error))==-1);
    CHECK(bytes==NULL && length==0);
    CHECK(le_dir_compare(missing,right,NULL,&diff,error,sizeof(error))==-1);
    free(missing);
    CHECK(le_dir_compare(same,right,NULL,&diff,error,sizeof(error))==-1);
    CHECK(le_read_file(left,&bytes,&length,error,sizeof(error))==-1);
    CHECK(le_read_file(NULL,&bytes,&length,error,sizeof(error))==-1);
    CHECK(le_path_type(left,error,sizeof(error))==LE_PATH_DIRECTORY);
    CHECK(le_path_type(same,error,sizeof(error))==LE_PATH_FILE);
#ifndef _WIN32
    CHECK(le_read_file(fifo,&bytes,&length,error,sizeof(error))==-1);
    char *rootlink=link_to(root,"root-link",left);
    char *rootlinkslash=le_path_join(rootlink,"");CHECK(rootlinkslash!=NULL);
    size_t n=strlen(rootlinkslash);
    char *expanded=(char *)realloc(rootlinkslash,n+2);CHECK(expanded!=NULL);rootlinkslash=expanded;
    rootlinkslash[n]='/';rootlinkslash[n+1]=0;
    CHECK(le_path_type(rootlinkslash,error,sizeof(error))==LE_PATH_SYMLINK);
    CHECK(le_dir_compare(rootlinkslash,right,NULL,&diff,error,sizeof(error))==-1);free(rootlinkslash);
    /* A regular file is rejected before allocating the oversized body. */
    char *large=write_text(root,"too-large","");
    int fd=open(large,O_WRONLY);CHECK(fd>=0);
    CHECK(ftruncate(fd,(off_t)LE_DIFF_MAX_BYTES+1)==0);CHECK(close(fd)==0);
    CHECK(le_read_file(large,&bytes,&length,error,sizeof(error))==-1);
    CHECK(strstr(error,"128 MiB")!=NULL);
    /* An unreadable subtree cannot make descendants look falsely one-sided. */
    if(geteuid()!=0) {
        char *blocked=directory(left,"blocked");rd=directory(right,"blocked");
        write_text(blocked,"child","left");write_text(rd,"child","right");
        CHECK(chmod(blocked,0000)==0);
        CHECK(le_dir_compare(left,right,NULL,&diff,error,sizeof(error))==0);
        expect(&diff,"blocked",LE_DIR_ERROR);expect(&diff,"blocked/child",LE_DIR_ERROR);
        CHECK(diff.errors==3);le_dir_free(&diff);CHECK(chmod(blocked,0700)==0);
    }
#endif
    /* Bound recursion deterministically on POSIX. Windows may enforce its
     * system MAX_PATH policy before this project depth bound is reached. */
#ifndef _WIN32
    char *deep_left=directory(root,"deep-left"),*deep_right=directory(root,"deep-right");
    char *parent=deep_left;
    for(unsigned i=0;i<LE_DIR_MAX_DEPTH+1;i++) parent=directory(parent,"d");
    CHECK(le_dir_compare(deep_left,deep_right,NULL,&diff,error,sizeof(error))==-1);
    CHECK(strstr(error,"128 levels")!=NULL);
#endif
    while(created_count) {
        size_t i=--created_count;
        if(is_dir[i]) remove_dir_path(created[i]);
        else CHECK(le_remove_file(created[i])==0);
        free(created[i]);
    }
    printf("LikeEditDirectoryTests passed %d checks\n",checks);
    return 0;
}
