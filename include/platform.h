#ifndef LIKEEDIT_PLATFORM_H
#define LIKEEDIT_PLATFORM_H
#include <stdint.h>
#include <stdio.h>
#ifdef _WIN32
#include <wchar.h>
#endif

typedef enum {
    LE_FILE_MISSING=0, LE_FILE_REGULAR, LE_FILE_DIRECTORY,
    LE_FILE_SYMLINK, LE_FILE_OTHER
} LE_FileKind;
typedef struct {
    LE_FileKind kind;
    uint64_t size;
    unsigned mode;
} LE_FileInfo;

/* All public paths are UTF-8. Missing paths are a successful MISSING result. */
FILE *le_fopen_utf8(const char *path,const char *mode);
int le_file_info(const char *path,int follow,LE_FileInfo *info);
int le_file_info_stream(FILE *stream,LE_FileInfo *info);
int le_temp_open(const char *dest,char **temp_path,FILE **stream);
int le_file_sync(FILE *stream);
int le_replace_file(const char *temporary,const char *destination);
int le_remove_file(const char *path);
int le_is_terminal(void);
void le_enable_shortcuts(void);
int le_display_width(uint32_t cp);
/* Call once at main entry. Windows replaces ANSI argv using the Unicode command
   line; POSIX leaves argv unchanged. Call le_free_args once before returning. */
int le_utf8_args(int *argc,char ***argv);
void le_free_args(void);
#ifdef _WIN32
wchar_t *le_path_wide(const char *utf8);
char *le_wide_utf8(const wchar_t *wide);
#endif
#endif
