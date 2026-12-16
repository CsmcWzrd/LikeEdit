#ifndef LIKEEDIT_DIFF_DIR_H
#define LIKEEDIT_DIFF_DIR_H

#include "diff.h"
#include <stddef.h>

/* Paths are UTF-8. Directory matching is case-sensitive on every platform. */
typedef enum {
    LE_PATH_MISSING=0, LE_PATH_FILE, LE_PATH_DIRECTORY, LE_PATH_SYMLINK,
    LE_PATH_OTHER, LE_PATH_ERROR
} LE_PathType;

typedef enum {
    LE_DIR_IDENTICAL=0, LE_DIR_CHANGED, LE_DIR_LEFT_ONLY, LE_DIR_RIGHT_ONLY,
    LE_DIR_TYPE_MISMATCH, LE_DIR_BINARY_DIFFERENT, LE_DIR_SYMLINK_DIFFERENT,
    LE_DIR_ERROR
} LE_DirStatus;

typedef struct {
    char *relative_path;
    LE_PathType left_type, right_type;
    LE_DirStatus status;
    char *message;
} LE_DirEntry;

typedef struct {
    LE_DirEntry *entries;
    size_t count;
    size_t differences;
    size_t errors;
} LE_DirDiff;

#define LE_DIR_MAX_ENTRIES 200000u
#define LE_DIR_MAX_DEPTH 128u
#define LE_DIR_MAX_PATH_BYTES 32768u

LE_PathType le_path_type(const char *path, char *error, size_t error_size);
char *le_path_join(const char *base, const char *relative);

/* Reads a regular file only; never intentionally follows a final symlink or
 * waits for a FIFO/device. On success data is malloc-owned and NUL-terminated
 * for convenience; length remains the exact byte count. Max 128 MiB. */
int le_read_file(const char *path, unsigned char **data, size_t *length,
                 char *error, size_t error_size);

/* Both roots must be real directories, not symlinks/reparse points. Every
 * descendant directory is included, so one-sided empty folders are visible.
 * No links are traversed. Returns 0 for a completed scan (inspect errors),
 * -1 on invalid roots, allocation failure, or a traversal bound. */
int le_dir_compare(const char *left_root, const char *right_root,
                   const LE_DiffOptions *options, LE_DirDiff *result,
                   char *error, size_t error_size);
void le_dir_free(LE_DirDiff *result);
const char *le_dir_status_name(LE_DirStatus status);

#endif
