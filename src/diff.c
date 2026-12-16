#include "diff.h"
#include "editor.h"
#include <limits.h>
#include <stdlib.h>
#include <string.h>

/* A bounded shortest-edit-script search. Each depth stores only its d+1
 * reachable diagonals. If a genuinely large edit distance exceeds either
 * budget, the unmatched middle becomes one exact delete/add block. Common
 * prefix/suffix and every source byte are still represented. */
#define LE_DIFF_MAX_DEPTH 4096u
#define LE_DIFF_MAX_TRACE ((size_t)32u * 1024u * 1024u)
#define LE_DIFF_MAX_WORK ((size_t)40000000u)

static int fail(char *error, size_t size, const char *message) {
    if (error && size) snprintf(error, size, "%s", message);
    return -1;
}
static uint64_t hash_byte(uint64_t hash, unsigned char byte) {
    return (hash ^ byte) * UINT64_C(1099511628211);
}
static unsigned char fold(unsigned char ch, const LE_DiffOptions *options) {
    if (options && options->ignore_case && ch >= 'A' && ch <= 'Z')
        ch = (unsigned char)(ch + ('a' - 'A'));
    return ch;
}
static LE_DiffEol normal_eol(LE_DiffEol eol, const LE_DiffOptions *options) {
    return options && options->ignore_eol && eol != LE_EOL_NONE ? LE_EOL_LF : eol;
}
static uint64_t line_hash(const LE_DiffLine *line, const LE_DiffOptions *options) {
    uint64_t hash = UINT64_C(14695981039346656037);
    for (size_t i = 0; i < line->length; i++) {
        unsigned char ch = (unsigned char)line->data[i];
        if (options && options->ignore_space && (ch == ' ' || ch == '\t')) continue;
        hash = hash_byte(hash, fold(ch, options));
    }
    return hash_byte(hash, (unsigned char)normal_eol(line->eol, options));
}
static int line_equal(const LE_DiffLine *a, const LE_DiffLine *b,
                      const LE_DiffOptions *options) {
    if (normal_eol(a->eol, options) != normal_eol(b->eol, options)) return 0;
    if (!options || (!options->ignore_space && !options->ignore_case))
        return a->length == b->length &&
               (!a->length || memcmp(a->data, b->data, a->length) == 0);
    size_t i = 0, j = 0;
    while (i < a->length || j < b->length) {
        if (options->ignore_space) {
            while (i < a->length && (a->data[i] == ' ' || a->data[i] == '\t')) i++;
            while (j < b->length && (b->data[j] == ' ' || b->data[j] == '\t')) j++;
        }
        if (i == a->length || j == b->length) return i == a->length && j == b->length;
        if (fold((unsigned char)a->data[i++], options) !=
            fold((unsigned char)b->data[j++], options)) return 0;
    }
    return 1;
}
void le_diff_text_free(LE_DiffText *text) {
    if (!text) return;
    free(text->lines); free(text->raw);
    memset(text, 0, sizeof(*text));
}
int le_diff_text_parse(LE_DiffText *out, const void *bytes, size_t length,
                       char *error, size_t error_size) {
    if (!out || (!bytes && length)) return fail(error, error_size, "Invalid text input");
    memset(out, 0, sizeof(*out));
    if (length > LE_DIFF_MAX_BYTES)
        return fail(error, error_size, "File exceeds the 128 MiB comparison limit");
    out->raw = (char *)malloc(length + 1);
    if (!out->raw) return fail(error, error_size, "Out of memory reading text");
    if (length) memcpy(out->raw, bytes, length);
    out->raw[length] = 0;
    out->length = length;
    out->bom = length >= 3 && memcmp(out->raw, "\xef\xbb\xbf", 3) == 0;
    if (!le_utf8_validate(out->raw, length)) {
        out->binary = 1;
        return 0;
    }
    size_t count = 0;
    for (size_t i = 0; i < length; i++) if (out->raw[i] == '\n') count++;
    if (length && out->raw[length - 1] != '\n') count++;
    if (count > LE_DIFF_MAX_LINES) {
        le_diff_text_free(out);
        return fail(error, error_size, "File exceeds the 1,000,000-line comparison limit");
    }
    if (!count) return 0;
    out->lines = (LE_DiffLine *)calloc(count, sizeof(*out->lines));
    if (!out->lines) {
        le_diff_text_free(out);
        return fail(error, error_size, "Out of memory indexing lines");
    }
    size_t start = 0;
    for (size_t i = 0; i <= length; i++) {
        if (i == length && start == length) break;
        if (i < length && out->raw[i] != '\n') continue;
        LE_DiffLine *line = &out->lines[out->count++];
        line->data = out->raw + start;
        line->length = i - start;
        line->eol = i == length ? LE_EOL_NONE : LE_EOL_LF;
        if (line->eol == LE_EOL_LF && line->length && out->raw[i - 1] == '\r') {
            line->length--;
            line->eol = LE_EOL_CRLF;
        }
        line->hash = line_hash(line, NULL);
        start = i + 1;
    }
    return 0;
}
int le_diff_text_equal(const LE_DiffText *a, const LE_DiffText *b,
                        const LE_DiffOptions *options) {
    if (!a || !b) return 0;
    if (a->binary || b->binary)
        return a->length == b->length && (!a->length || memcmp(a->raw, b->raw, a->length) == 0);
    if (a->count != b->count) return 0;
    for (size_t i = 0; i < a->count; i++)
        if (!line_equal(&a->lines[i], &b->lines[i], options)) return 0;
    return 1;
}
void le_diff_free(LE_Diff *diff) {
    if (!diff) return;
    free(diff->rows); free(diff->hunks);
    memset(diff, 0, sizeof(*diff));
}

typedef struct {
    const LE_DiffText *a, *b;
    const LE_DiffOptions *options;
    uint64_t *a_hash, *b_hash;
    size_t work;
} Search;
static int equal_at(const Search *search, size_t a, size_t b) {
    uint64_t ah = search->a_hash ? search->a_hash[a] : search->a->lines[a].hash;
    uint64_t bh = search->b_hash ? search->b_hash[b] : search->b->lines[b].hash;
    return ah == bh && line_equal(&search->a->lines[a], &search->b->lines[b], search->options);
}
static void emit(LE_Diff *out, size_t a, size_t b, LE_DiffKind kind) {
    LE_DiffRow row = {a, b, kind};
    out->rows[out->count++] = row;
}
static int previous(const int *row, int depth, int diagonal) {
    return row[(diagonal + depth) / 2];
}
static int shortest_middle(Search *search, size_t a0, size_t a1,
                            size_t b0, size_t b1, LE_Diff *out) {
    size_t n = a1 - a0, m = b1 - b0;
    if (!n || !m) {
        for (size_t i = a0; i < a1; i++) emit(out, i, LE_DIFF_NONE, LE_DIFF_REMOVE);
        for (size_t j = b0; j < b1; j++) emit(out, LE_DIFF_NONE, j, LE_DIFF_ADD);
        return 0;
    }
    int **trace = (int **)calloc(LE_DIFF_MAX_DEPTH + 1, sizeof(*trace));
    if (!trace) return -1;
    int found = -1;
    size_t trace_bytes = 0, allocated = 0;
    size_t maxdepth = n + m;
    if (maxdepth > LE_DIFF_MAX_DEPTH) maxdepth = LE_DIFF_MAX_DEPTH;
    for (size_t depth = 0; depth <= maxdepth; depth++) {
        size_t bytes = (depth + 1) * sizeof(int);
        if (bytes > LE_DIFF_MAX_TRACE - trace_bytes) break;
        int *row = (int *)malloc(bytes);
        if (!row) {
            for (size_t z = 0; z < allocated; z++) free(trace[z]);
            free(trace); return -1;
        }
        trace[depth] = row; allocated++;
        trace_bytes += bytes;
        int d = (int)depth;
        int stopped = 0;
        for (int k = -d; k <= d; k += 2) {
            if (++search->work > LE_DIFF_MAX_WORK) { stopped = 1; break; }
            int x;
            if (!d) x = 0;
            else if (k == -d || (k != d && previous(trace[d - 1], d - 1, k - 1) <
                                                    previous(trace[d - 1], d - 1, k + 1)))
                x = previous(trace[d - 1], d - 1, k + 1);
            else x = previous(trace[d - 1], d - 1, k - 1) + 1;
            int y = x - k;
            while (x >= 0 && y >= 0 && (size_t)x < n && (size_t)y < m &&
                   equal_at(search, a0 + (size_t)x, b0 + (size_t)y)) {
                x++; y++;
                if (++search->work > LE_DIFF_MAX_WORK) { stopped = 1; break; }
            }
            if (stopped) break;
            row[(k + d) / 2] = x;
            if ((size_t)x >= n && (size_t)y >= m) { found = d; break; }
        }
        if (found >= 0 || stopped) break;
    }
    if (found >= 0) {
        size_t begin = out->count;
        int x = (int)n, y = (int)m;
        for (int d = found; d > 0; d--) {
            int k = x - y;
            int pk;
            if (k == -d || (k != d && previous(trace[d - 1], d - 1, k - 1) <
                                                    previous(trace[d - 1], d - 1, k + 1))) pk = k + 1;
            else pk = k - 1;
            int px = previous(trace[d - 1], d - 1, pk), py = px - pk;
            while (x > px && y > py) {
                x--; y--; emit(out, a0 + (size_t)x, b0 + (size_t)y, LE_DIFF_EQUAL);
            }
            if (x == px) { y--; emit(out, LE_DIFF_NONE, b0 + (size_t)y, LE_DIFF_ADD); }
            else { x--; emit(out, a0 + (size_t)x, LE_DIFF_NONE, LE_DIFF_REMOVE); }
        }
        while (x > 0 && y > 0) {
            x--; y--; emit(out, a0 + (size_t)x, b0 + (size_t)y, LE_DIFF_EQUAL);
        }
        for (size_t i = begin, j = out->count; i < j && i < --j; i++) {
            LE_DiffRow swap = out->rows[i]; out->rows[i] = out->rows[j]; out->rows[j] = swap;
        }
    } else {
        out->fallback = 1;
        for (size_t i = a0; i < a1; i++) emit(out, i, LE_DIFF_NONE, LE_DIFF_REMOVE);
        for (size_t j = b0; j < b1; j++) emit(out, LE_DIFF_NONE, j, LE_DIFF_ADD);
    }
    for (size_t i = 0; i < allocated; i++) free(trace[i]);
    free(trace);
    return 0;
}
static void align_rows(LE_Diff *diff) {
    size_t input = 0, output = 0;
    while (input < diff->count) {
        if (diff->rows[input].kind == LE_DIFF_EQUAL) {
            diff->rows[output++] = diff->rows[input++];
            continue;
        }
        size_t left = LE_DIFF_NONE, right = LE_DIFF_NONE, nl = 0, nr = 0;
        while (input < diff->count && diff->rows[input].kind != LE_DIFF_EQUAL) {
            if (diff->rows[input].left != LE_DIFF_NONE) {
                if (!nl) left = diff->rows[input].left;
                nl++;
            }
            if (diff->rows[input].right != LE_DIFF_NONE) {
                if (!nr) right = diff->rows[input].right;
                nr++;
            }
            input++;
        }
        diff->hunks[diff->hunk_count++] = output;
        size_t length = nl > nr ? nl : nr;
        for (size_t j = 0; j < length; j++) {
            LE_DiffRow row;
            row.left = j < nl ? left + j : LE_DIFF_NONE;
            row.right = j < nr ? right + j : LE_DIFF_NONE;
            row.kind = j < nl && j < nr ? LE_DIFF_CHANGE : j < nl ? LE_DIFF_REMOVE : LE_DIFF_ADD;
            diff->rows[output++] = row;
        }
    }
    diff->count = output;
    diff->different = diff->hunk_count != 0;
}
int le_diff_build(const LE_DiffText *a, const LE_DiffText *b,
                   const LE_DiffOptions *options, LE_Diff *out,
                   char *error, size_t error_size) {
    if (!a || !b || !out) return fail(error, error_size, "Invalid comparison input");
    memset(out, 0, sizeof(*out));
    if (a->binary || b->binary) {
        out->different = !le_diff_text_equal(a, b, options);
        return 0;
    }
    if (a->count > LE_DIFF_MAX_LINES || b->count > LE_DIFF_MAX_LINES)
        return fail(error, error_size, "Too many input lines");
    size_t capacity = a->count + b->count;
    if (!capacity) return 0;
    out->rows = (LE_DiffRow *)malloc(capacity * sizeof(*out->rows));
    out->hunks = (size_t *)malloc(capacity * sizeof(*out->hunks));
    if (!out->rows || !out->hunks) {
        le_diff_free(out); return fail(error, error_size, "Out of memory building comparison");
    }
    Search search;
    memset(&search, 0, sizeof(search));
    search.a = a; search.b = b; search.options = options;
    if (options && (options->ignore_eol || options->ignore_space || options->ignore_case)) {
        search.a_hash = (uint64_t *)malloc((a->count ? a->count : 1) * sizeof(uint64_t));
        search.b_hash = (uint64_t *)malloc((b->count ? b->count : 1) * sizeof(uint64_t));
        if (!search.a_hash || !search.b_hash) {
            free(search.a_hash); free(search.b_hash); le_diff_free(out);
            return fail(error, error_size, "Out of memory normalizing lines");
        }
        for (size_t i = 0; i < a->count; i++) search.a_hash[i] = line_hash(&a->lines[i], options);
        for (size_t i = 0; i < b->count; i++) search.b_hash[i] = line_hash(&b->lines[i], options);
    }
    size_t prefix = 0;
    while (prefix < a->count && prefix < b->count && equal_at(&search, prefix, prefix)) prefix++;
    size_t aend = a->count, bend = b->count;
    while (aend > prefix && bend > prefix && equal_at(&search, aend - 1, bend - 1)) { aend--; bend--; }
    for (size_t i = 0; i < prefix; i++) emit(out, i, i, LE_DIFF_EQUAL);
    int rc = shortest_middle(&search, prefix, aend, prefix, bend, out);
    free(search.a_hash); free(search.b_hash);
    if (rc) { le_diff_free(out); return fail(error, error_size, "Out of memory finding changes"); }
    while (aend < a->count) { emit(out, aend, bend, LE_DIFF_EQUAL); aend++; bend++; }
    align_rows(out);
    return 0;
}

/* Quote unusual bytes in labels to keep pathnames from injecting terminal
 * control sequences or corrupting unified headers. Standard filenames remain
 * plain. This follows the conventional C-style quoted pathname notation. */
static int label(FILE *stream, const char *path) {
    if (!path) path = "";
    int quoted = 0;
    for (const unsigned char *p = (const unsigned char *)path; *p; p++)
        if (*p < 32 || *p == 127 || *p == '"' || *p == '\\' || *p == '\t' || *p == ' ') quoted = 1;
    if (quoted && fputc('"', stream) == EOF) return -1;
    for (const unsigned char *p = (const unsigned char *)path; *p; p++) {
        if (*p == '"' || *p == '\\') { if (fputc('\\', stream) == EOF || fputc(*p, stream) == EOF) return -1; }
        else if (*p == '\n') { if (fputs("\\n", stream) == EOF) return -1; }
        else if (*p == '\r') { if (fputs("\\r", stream) == EOF) return -1; }
        else if (*p == '\t') { if (fputs("\\t", stream) == EOF) return -1; }
        else if (*p < 32 || *p == 127) { if (fprintf(stream, "\\%03o", (unsigned int)*p) < 0) return -1; }
        else if (fputc(*p, stream) == EOF) return -1;
    }
    if (quoted && fputc('"', stream) == EOF) return -1;
    return 0;
}
static int print_line(FILE *stream, char prefix, const LE_DiffLine *line) {
    if (fputc(prefix, stream) == EOF) return -1;
    if (line->length && fwrite(line->data, 1, line->length, stream) != line->length) return -1;
    if (line->eol == LE_EOL_CRLF && fputc('\r', stream) == EOF) return -1;
    if (fputc('\n', stream) == EOF) return -1;
    if (line->eol == LE_EOL_NONE && fputs("\\ No newline at end of file\n", stream) == EOF) return -1;
    return 0;
}
static int print_range(FILE *stream, size_t first, size_t count) {
    if (count == 1) return fprintf(stream, "%zu", first + 1) < 0 ? -1 : 0;
    return fprintf(stream, "%zu,%zu", count ? first + 1 : first, count) < 0 ? -1 : 0;
}
int le_diff_write_unified(FILE *stream, const LE_DiffText *a,
                           const LE_DiffText *b, const LE_Diff *diff,
                           const char *a_label, const char *b_label,
                           size_t context) {
    if (!stream || !a || !b || !diff) return -1;
    if (!diff->different) return ferror(stream) ? -1 : 0;
    if (a->binary || b->binary) {
        if (fputs("Binary files ", stream) == EOF || label(stream, a_label) ||
            fputs(" and ", stream) == EOF || label(stream, b_label) ||
            fputs(" differ\n", stream) == EOF) return -1;
        return 0;
    }
    if (fputs("--- ", stream) == EOF || label(stream, a_label) || fputc('\n', stream) == EOF ||
        fputs("+++ ", stream) == EOF || label(stream, b_label) || fputc('\n', stream) == EOF) return -1;
    size_t scan = 0, left_before = 0, right_before = 0;
    while (scan < diff->count) {
        size_t change = scan;
        while (change < diff->count && diff->rows[change].kind == LE_DIFF_EQUAL) change++;
        if (change == diff->count) break;
        size_t start = change > context ? change - context : 0;
        if (start < scan) start = scan;
        while (scan < start) {
            if (diff->rows[scan].left != LE_DIFF_NONE) left_before++;
            if (diff->rows[scan].right != LE_DIFF_NONE) right_before++;
            scan++;
        }
        size_t end = change;
        for (;;) {
            while (end < diff->count && diff->rows[end].kind != LE_DIFF_EQUAL) end++;
            size_t equal_end = end;
            while (equal_end < diff->count && diff->rows[equal_end].kind == LE_DIFF_EQUAL) equal_end++;
            size_t gap = equal_end - end;
            /* Adjacent context windows overlap or touch: emit one hunk. */
            if (equal_end < diff->count && (gap <= context || gap - context <= context)) {
                end = equal_end; continue;
            }
            size_t tail = gap < context ? gap : context;
            end += tail; break;
        }
        size_t nl = 0, nr = 0;
        for (size_t i = start; i < end; i++) {
            if (diff->rows[i].left != LE_DIFF_NONE) nl++;
            if (diff->rows[i].right != LE_DIFF_NONE) nr++;
        }
        if (fputs("@@ -", stream) == EOF || print_range(stream, left_before, nl) ||
            fputs(" +", stream) == EOF || print_range(stream, right_before, nr) ||
            fputs(" @@\n", stream) == EOF) return -1;
        for (size_t i = start; i < end;) {
            if (diff->rows[i].kind == LE_DIFF_EQUAL) {
                if (print_line(stream, ' ', &a->lines[diff->rows[i].left])) return -1;
                i++;
            } else {
                size_t stop = i;
                while (stop < end && diff->rows[stop].kind != LE_DIFF_EQUAL) stop++;
                for (size_t j = i; j < stop; j++)
                    if (diff->rows[j].left != LE_DIFF_NONE &&
                        print_line(stream, '-', &a->lines[diff->rows[j].left])) return -1;
                for (size_t j = i; j < stop; j++)
                    if (diff->rows[j].right != LE_DIFF_NONE &&
                        print_line(stream, '+', &b->lines[diff->rows[j].right])) return -1;
                i = stop;
            }
        }
        left_before += nl; right_before += nr; scan = end;
    }
    return ferror(stream) ? -1 : 0;
}
