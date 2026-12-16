#ifndef LIKEEDIT_DIFF_H
#define LIKEEDIT_DIFF_H

#include <stddef.h>
#include <stdint.h>
#include <stdio.h>

#define LE_DIFF_MAX_BYTES ((size_t)128u * 1024u * 1024u)
#define LE_DIFF_MAX_LINES ((size_t)1000000u)
#define LE_DIFF_NONE SIZE_MAX

typedef enum { LE_EOL_NONE = 0, LE_EOL_LF = 1, LE_EOL_CRLF = 2 } LE_DiffEol;
typedef enum {
    LE_DIFF_EQUAL = 0, LE_DIFF_ADD = 1, LE_DIFF_REMOVE = 2, LE_DIFF_CHANGE = 3
} LE_DiffKind;

typedef struct {
    const char *data;          /* Slice of LE_DiffText.raw; no terminating NUL. */
    size_t length;             /* Does not include LF or CRLF terminator. */
    LE_DiffEol eol;
    uint64_t hash;
} LE_DiffLine;

typedef struct {
    char *raw;                 /* Owned, plus a convenient trailing NUL. */
    size_t length;
    LE_DiffLine *lines;
    size_t count;              /* Empty file has zero lines. */
    int binary;               /* NUL or invalid UTF-8; no text lines. */
    int bom;                  /* UTF-8 BOM present, retained in line 0. */
} LE_DiffText;

typedef struct {
    int ignore_eol;            /* Ignore LF versus CRLF, not missing final LF. */
    int ignore_space;          /* Ignore all ASCII space and tab characters. */
    int ignore_case;           /* ASCII case folding only. */
} LE_DiffOptions;

typedef struct {
    size_t left;              /* Zero-based line or LE_DIFF_NONE. */
    size_t right;
    LE_DiffKind kind;
} LE_DiffRow;

typedef struct {
    LE_DiffRow *rows;
    size_t count;
    size_t *hunks;             /* Row index of each contiguous changed block. */
    size_t hunk_count;
    int different;
    int fallback;             /* Work/memory cap reached; valid coarse diff. */
} LE_Diff;

/* Initialize outputs to zero; free before reusing. Parse copies the bytes. */
int le_diff_text_parse(LE_DiffText *out, const void *bytes, size_t length,
                       char *error, size_t error_size);
void le_diff_text_free(LE_DiffText *text);
int le_diff_text_equal(const LE_DiffText *left, const LE_DiffText *right,
                        const LE_DiffOptions *options);
int le_diff_build(const LE_DiffText *left, const LE_DiffText *right,
                   const LE_DiffOptions *options, LE_Diff *out,
                   char *error, size_t error_size);
void le_diff_free(LE_Diff *diff);

/* Returns 0 on success, -1 on output failure. Binary inputs get a summary.
 * Normal comparison emits a patch preserving source EOL and final-newline
 * distinctions. Comparisons with ignore flags describe semantic matches and
 * should not be treated as byte-exact patches. Labels are escaped for terminal
 * safety; content is emitted verbatim for interoperable unified patch output.
 */
int le_diff_write_unified(FILE *stream, const LE_DiffText *left,
                           const LE_DiffText *right, const LE_Diff *diff,
                           const char *left_label, const char *right_label,
                           size_t context);

#endif
