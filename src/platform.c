#define _XOPEN_SOURCE 700
#define _POSIX_C_SOURCE 200809L
#include "platform.h"
#include <errno.h>
#include <limits.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>
#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <shellapi.h>
#include <io.h>
#include <fcntl.h>
#include <share.h>
#include <sys/stat.h>
#else
#include <sys/stat.h>
#include <termios.h>
#include <unistd.h>
#endif

#ifdef _WIN32
static char **owned_argv;
static int owned_argc;
static void win_error(void) {
    DWORD e=GetLastError();
    switch(e) {
        case ERROR_FILE_NOT_FOUND:case ERROR_PATH_NOT_FOUND:errno=ENOENT;break;
        case ERROR_ACCESS_DENIED:case ERROR_SHARING_VIOLATION:errno=EACCES;break;
        case ERROR_ALREADY_EXISTS:case ERROR_FILE_EXISTS:errno=EEXIST;break;
        case ERROR_NOT_ENOUGH_MEMORY:case ERROR_OUTOFMEMORY:errno=ENOMEM;break;
        case ERROR_FILENAME_EXCED_RANGE:errno=ENAMETOOLONG;break;
        default:errno=EIO;break;
    }
}
wchar_t *le_path_wide(const char *s) {
    int n;wchar_t *out;
    if(!s){errno=EINVAL;return NULL;}
    n=MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,s,-1,NULL,0);
    if(!n){errno=EILSEQ;return NULL;}
    out=(wchar_t *)malloc((size_t)n*sizeof(*out));
    if(!out){errno=ENOMEM;return NULL;}
    if(!MultiByteToWideChar(CP_UTF8,MB_ERR_INVALID_CHARS,s,-1,out,n)) {
        free(out);errno=EILSEQ;return NULL;
    }
    /* Extended Windows paths do not normalize separators themselves. */
    for(int i=0;i<n;i++) if(out[i]==L'/') out[i]=L'\\';
    return out;
}
char *le_wide_utf8(const wchar_t *s) {
    int n;char *out;
    if(!s){errno=EINVAL;return NULL;}
    n=WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,s,-1,NULL,0,NULL,NULL);
    if(!n){errno=EILSEQ;return NULL;}
    out=(char *)malloc((size_t)n);
    if(!out){errno=ENOMEM;return NULL;}
    if(!WideCharToMultiByte(CP_UTF8,WC_ERR_INVALID_CHARS,s,-1,out,n,NULL,NULL)) {
        free(out);errno=EILSEQ;return NULL;
    }
    return out;
}
int le_utf8_args(int *argc,char ***argv) {
    wchar_t **wargv;int n;
    if(owned_argv){errno=EINVAL;return -1;}
    wargv=CommandLineToArgvW(GetCommandLineW(),&n);
    if(!wargv){win_error();return -1;}
    owned_argv=(char **)calloc((size_t)n+1,sizeof(*owned_argv));
    if(!owned_argv){LocalFree(wargv);errno=ENOMEM;return -1;}
    owned_argc=n;
    for(int i=0;i<n;i++) if(!(owned_argv[i]=le_wide_utf8(wargv[i]))) {
        LocalFree(wargv);le_free_args();return -1;
    }
    LocalFree(wargv);*argc=n;*argv=owned_argv;return 0;
}
void le_free_args(void) {
    for(int i=0;i<owned_argc;i++) free(owned_argv[i]);
    free(owned_argv);owned_argv=NULL;owned_argc=0;
}
FILE *le_fopen_utf8(const char *path,const char *mode) {
    wchar_t *p=le_path_wide(path),*m=le_path_wide(mode);FILE *f=NULL;
    if(p&&m) f=_wfopen(p,m);
    free(p);free(m);return f;
}
int le_file_info(const char *path,int follow,LE_FileInfo *info) {
    wchar_t *p;WIN32_FILE_ATTRIBUTE_DATA a;
    memset(info,0,sizeof(*info));
    p=le_path_wide(path);if(!p)return -1;
    if(!GetFileAttributesExW(p,GetFileExInfoStandard,&a)) {
        DWORD e=GetLastError();free(p);SetLastError(e);win_error();
        if(errno==ENOENT){info->kind=LE_FILE_MISSING;return 0;}return -1;
    }
    if(!follow&&(a.dwFileAttributes&FILE_ATTRIBUTE_REPARSE_POINT))info->kind=LE_FILE_SYMLINK;
    else if(a.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY)info->kind=LE_FILE_DIRECTORY;
    else if(a.dwFileAttributes&FILE_ATTRIBUTE_DEVICE)info->kind=LE_FILE_OTHER;
    else info->kind=LE_FILE_REGULAR;
    info->size=((uint64_t)a.nFileSizeHigh<<32)|a.nFileSizeLow;
    info->mode=(a.dwFileAttributes&FILE_ATTRIBUTE_READONLY)?0444u:0666u;
    free(p);return 0;
}
int le_file_info_stream(FILE *f,LE_FileInfo *info) {
    struct _stat64 st;memset(info,0,sizeof(*info));
    if(_fstat64(_fileno(f),&st))return -1;
    info->kind=(st.st_mode&_S_IFMT)==_S_IFREG?LE_FILE_REGULAR:
               (st.st_mode&_S_IFMT)==_S_IFDIR?LE_FILE_DIRECTORY:LE_FILE_OTHER;
    if(st.st_size<0){errno=EIO;return -1;}
    info->size=(uint64_t)st.st_size;info->mode=(unsigned)st.st_mode;return 0;
}
int le_temp_open(const char *dest,char **name,FILE **stream) {
    size_t n=strlen(dest);char *p;static unsigned counter;
    if(n>SIZE_MAX-80){errno=ENAMETOOLONG;return -1;}
    p=(char *)malloc(n+80);if(!p){errno=ENOMEM;return -1;}
    for(unsigned attempt=0;attempt<100;attempt++) {
        int fd=-1;wchar_t *wp;
        snprintf(p,n+80,"%s.likeedit-%lu-%llu-%u.tmp",dest,
            (unsigned long)GetCurrentProcessId(),(unsigned long long)GetTickCount64(),++counter);
        wp=le_path_wide(p);if(!wp){free(p);return -1;}
        errno_t er=_wsopen_s(&fd,wp,_O_CREAT|_O_EXCL|_O_RDWR|_O_BINARY,_SH_DENYNO,_S_IREAD|_S_IWRITE);
        free(wp);
        if(er==EEXIST)continue;
        if(er){free(p);errno=(int)er;return -1;}
        *stream=_fdopen(fd,"wb");
        if(!*stream){int saved=errno;_close(fd);le_remove_file(p);free(p);errno=saved;return -1;}
        *name=p;return 0;
    }
    free(p);errno=EEXIST;return -1;
}
int le_file_sync(FILE *stream){return _commit(_fileno(stream));}
int le_replace_file(const char *temporary,const char *destination) {
    wchar_t *t=le_path_wide(temporary),*d=le_path_wide(destination);int rc=-1;
    if(t&&d){if(MoveFileExW(t,d,MOVEFILE_REPLACE_EXISTING|MOVEFILE_WRITE_THROUGH))rc=0;else win_error();}
    free(t);free(d);return rc;
}
int le_remove_file(const char *path) {
    wchar_t *p=le_path_wide(path);int rc=-1;
    if(p){rc=_wunlink(p);free(p);}return rc;
}
int le_is_terminal(void) {
    DWORD mode;
    return GetConsoleMode(GetStdHandle(STD_INPUT_HANDLE),&mode)&&
           GetConsoleMode(GetStdHandle(STD_OUTPUT_HANDLE),&mode);
}
void le_enable_shortcuts(void) {}
#else
int le_utf8_args(int *argc,char ***argv){(void)argc;(void)argv;return 0;}
void le_free_args(void) {}
FILE *le_fopen_utf8(const char *path,const char *mode){return fopen(path,mode);}
static int stat_info(const struct stat *st,LE_FileInfo *info) {
    info->kind=S_ISREG(st->st_mode)?LE_FILE_REGULAR:S_ISDIR(st->st_mode)?LE_FILE_DIRECTORY:
               S_ISLNK(st->st_mode)?LE_FILE_SYMLINK:LE_FILE_OTHER;
    if(st->st_size<0){errno=EIO;return -1;}
    info->size=(uint64_t)st->st_size;info->mode=(unsigned)st->st_mode;return 0;
}
int le_file_info(const char *path,int follow,LE_FileInfo *info) {
    struct stat st;memset(info,0,sizeof(*info));
    if((follow?stat(path,&st):lstat(path,&st))) {
        if(errno==ENOENT){info->kind=LE_FILE_MISSING;return 0;}return -1;
    }
    return stat_info(&st,info);
}
int le_file_info_stream(FILE *stream,LE_FileInfo *info) {
    struct stat st;memset(info,0,sizeof(*info));
    if(fstat(fileno(stream),&st))return -1;
    return stat_info(&st,info);
}
int le_temp_open(const char *dest,char **name,FILE **stream) {
    size_t n=strlen(dest);char *p;int fd;struct stat st;
    if(n>SIZE_MAX-24){errno=ENAMETOOLONG;return -1;}
    p=(char *)malloc(n+24);if(!p){errno=ENOMEM;return -1;}
    snprintf(p,n+24,"%s.likeedit-XXXXXX",dest);
    fd=mkstemp(p);if(fd<0){free(p);return -1;}
    if(stat(dest,&st)==0 && fchmod(fd,st.st_mode&07777)) {
        int saved=errno;close(fd);unlink(p);free(p);errno=saved;return -1;
    }
    *stream=fdopen(fd,"wb");
    if(!*stream){int saved=errno;close(fd);unlink(p);free(p);errno=saved;return -1;}
    *name=p;return 0;
}
int le_file_sync(FILE *stream){return fsync(fileno(stream));}
int le_replace_file(const char *temporary,const char *destination){return rename(temporary,destination);}
int le_remove_file(const char *path){return unlink(path);}
int le_is_terminal(void){return isatty(STDIN_FILENO)&&isatty(STDOUT_FILENO);}
void le_enable_shortcuts(void) {
    struct termios t;
    if(tcgetattr(STDIN_FILENO,&t)==0){t.c_iflag&=(tcflag_t)~(IXON|IXOFF);(void)tcsetattr(STDIN_FILENO,TCSANOW,&t);}
}
#endif

int le_display_width(uint32_t cp) {
    if(cp<32||(cp>=0x7f&&cp<0xa0))return 1;
#ifndef _WIN32
    int width=wcwidth((wchar_t)cp);
    return width<0?1:width;
#else
    /* Console cell widths: Unicode combining marks and common East Asian
       wide/fullwidth ranges. Emoji presentation varies with the terminal font. */
    if(cp<=0xffff) {
        wchar_t ch=(wchar_t)cp;WORD type=0;
        if(GetStringTypeW(CT_CTYPE3,&ch,1,&type)&&
           (type&(C3_NONSPACING|C3_DIACRITIC|C3_VOWELMARK)))return 0;
    }
    if(cp==0x200d||(cp>=0xfe00&&cp<=0xfe0f)||(cp>=0xe0100&&cp<=0xe01ef))return 0;
    /* The native CHAR_INFO buffer stores a surrogate pair in two cells. */
    if(cp>=0x10000)return 2;
    if(cp>=0x1100&&(cp<=0x115f||cp==0x2329||cp==0x232a||
        (cp>=0x2e80&&cp<=0xa4cf&&cp!=0x303f)||(cp>=0xac00&&cp<=0xd7a3)||
        (cp>=0xf900&&cp<=0xfaff)||(cp>=0xfe10&&cp<=0xfe19)||
        (cp>=0xfe30&&cp<=0xfe6f)||(cp>=0xff00&&cp<=0xff60)||
        (cp>=0xffe0&&cp<=0xffe6)||(cp>=0x1f300&&cp<=0x1faff)||
        (cp>=0x20000&&cp<=0x3fffd)))return 2;
    return 1;
#endif
}
