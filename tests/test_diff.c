#include "diff.h"
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static unsigned long checks;
#define CHECK(x) do { checks++; if (!(x)) { \
    fprintf(stderr, "FAIL %s:%d: %s\n", __FILE__, __LINE__, #x); exit(1); \
} } while (0)

static LE_DiffText text(const char *s) {
    LE_DiffText result;
    char error[256] = {0};
    CHECK(le_diff_text_parse(&result, s, strlen(s), error, sizeof(error)) == 0);
    return result;
}
static LE_Diff compare(const LE_DiffText *a, const LE_DiffText *b, const LE_DiffOptions *options) {
    LE_Diff result;
    char error[256] = {0};
    CHECK(le_diff_build(a, b, options, &result, error, sizeof(error)) == 0);
    return result;
}
static char *unified(const LE_DiffText *a, const LE_DiffText *b, const LE_Diff *d,
                      const char *alabel, const char *blabel, size_t context) {
    FILE *f = tmpfile(); CHECK(f != NULL);
    CHECK(le_diff_write_unified(f, a, b, d, alabel, blabel, context) == 0);
    CHECK(fflush(f) == 0);
    CHECK(fseek(f, 0, SEEK_END) == 0);
    long size = ftell(f); CHECK(size >= 0);
    CHECK(fseek(f, 0, SEEK_SET) == 0);
    char *out = (char *)malloc((size_t)size + 1); CHECK(out != NULL);
    CHECK(fread(out, 1, (size_t)size, f) == (size_t)size);
    out[size] = 0; CHECK(fclose(f) == 0);
    return out;
}
static void check_rows(const LE_DiffText *a, const LE_DiffText *b, const LE_Diff *d) {
    size_t ai = 0, bi = 0, hi = 0;
    int changed = 0;
    for (size_t i = 0; i < d->count; i++) {
        const LE_DiffRow *r = &d->rows[i];
        CHECK(r->left != LE_DIFF_NONE || r->right != LE_DIFF_NONE);
        if (r->left != LE_DIFF_NONE) CHECK(r->left == ai++ && r->left < a->count);
        if (r->right != LE_DIFF_NONE) CHECK(r->right == bi++ && r->right < b->count);
        if (r->kind == LE_DIFF_EQUAL) {
            CHECK(r->left != LE_DIFF_NONE && r->right != LE_DIFF_NONE);
            const LE_DiffLine *al = &a->lines[r->left], *bl = &b->lines[r->right];
            CHECK(al->length == bl->length && al->eol == bl->eol &&
                  memcmp(al->data, bl->data, al->length) == 0);
            changed = 0;
        } else {
            if (!changed) { CHECK(hi < d->hunk_count); CHECK(d->hunks[hi++] == i); }
            if (r->kind == LE_DIFF_ADD) CHECK(r->left == LE_DIFF_NONE);
            if (r->kind == LE_DIFF_REMOVE) CHECK(r->right == LE_DIFF_NONE);
            if (r->kind == LE_DIFF_CHANGE) CHECK(r->left != LE_DIFF_NONE && r->right != LE_DIFF_NONE);
            changed = 1;
        }
    }
    CHECK(ai == a->count && bi == b->count && hi == d->hunk_count);
    CHECK(d->different == (d->hunk_count != 0));
}
static void exact(const char *as, const char *bs, size_t context, const char *expected) {
    LE_DiffText a = text(as), b = text(bs);
    LE_Diff d = compare(&a, &b, NULL);
    check_rows(&a, &b, &d);
    char *got = unified(&a, &b, &d, "a", "b", context);
    if (strcmp(got, expected)) {
        fprintf(stderr, "Unified mismatch\nExpected:\n%s\nActual:\n%s\n", expected, got);
        exit(1);
    }
    checks++;
    free(got); le_diff_free(&d); le_diff_text_free(&a); le_diff_text_free(&b);
}
static unsigned int state = 0x52d29e3u;
static unsigned int random_u32(void) {
    state = state * 1664525u + 1013904223u; return state;
}
static void random_oracle(void) {
    for (unsigned int trial = 0; trial < 6000; trial++) {
        char as[128] = {0}, bs[128] = {0};
        unsigned int n = random_u32() % 27, m = random_u32() % 27;
        for (unsigned int i = 0; i < n; i++) { as[2 * i] = (char)('a' + random_u32() % 6); as[2 * i + 1] = '\n'; }
        for (unsigned int j = 0; j < m; j++) { bs[2 * j] = (char)('a' + random_u32() % 6); bs[2 * j + 1] = '\n'; }
        unsigned int lcs[28][28] = {{0}};
        for (unsigned int i = 1; i <= n; i++) for (unsigned int j = 1; j <= m; j++) {
            if (as[2 * (i - 1)] == bs[2 * (j - 1)]) lcs[i][j] = lcs[i - 1][j - 1] + 1;
            else lcs[i][j] = lcs[i - 1][j] > lcs[i][j - 1] ? lcs[i - 1][j] : lcs[i][j - 1];
        }
        LE_DiffText a = text(as), b = text(bs);
        LE_Diff d = compare(&a, &b, NULL);
        check_rows(&a, &b, &d);
        size_t equal = 0;
        for (size_t i = 0; i < d.count; i++) if (d.rows[i].kind == LE_DIFF_EQUAL) equal++;
        CHECK(equal == lcs[n][m]);
        CHECK(!d.fallback);
        CHECK(le_diff_text_equal(&a, &b, NULL) == !d.different);
        le_diff_free(&d); le_diff_text_free(&a); le_diff_text_free(&b);
    }
}
static void options(void) {
    LE_DiffOptions opts = {0, 0, 0};
    LE_DiffText a = text("int X = 1;\r\n\treturn X;\r\n"), b = text("INTX=1;\nreturnX;\n");
    CHECK(!le_diff_text_equal(&a, &b, &opts));
    opts.ignore_space = 1; opts.ignore_case = 1;
    CHECK(!le_diff_text_equal(&a, &b, &opts));
    opts.ignore_eol = 1;
    CHECK(le_diff_text_equal(&a, &b, &opts));
    LE_Diff d = compare(&a, &b, &opts); CHECK(!d.different && d.count == 2);
    le_diff_free(&d); le_diff_text_free(&a); le_diff_text_free(&b);
    a = text("x\n"); b = text("x");
    CHECK(!le_diff_text_equal(&a, &b, &opts));
    d = compare(&a, &b, &opts); CHECK(d.different);
    le_diff_free(&d); le_diff_text_free(&a); le_diff_text_free(&b);
    a = text("\xc3\x89\n"); b = text("\xc3\xa9\n");
    CHECK(!le_diff_text_equal(&a, &b, &opts));
    le_diff_text_free(&a); le_diff_text_free(&b);
    a = text("  \t\n"); b = text("\n");
    CHECK(le_diff_text_equal(&a, &b, &opts));
    le_diff_text_free(&a); le_diff_text_free(&b);
}
static void binary_and_limits(void) {
    const unsigned char bytes[] = {'a', 0, 'b'};
    LE_DiffText a = {0}, b = {0}; char error[128] = {0};
    CHECK(le_diff_text_parse(&a, bytes, sizeof(bytes), error, sizeof(error)) == 0);
    CHECK(a.binary && a.count == 0 && a.length == 3);
    CHECK(le_diff_text_parse(&b, "a\xff", 2, error, sizeof(error)) == 0);
    CHECK(b.binary);
    LE_Diff d = compare(&a, &b, NULL); CHECK(d.different && d.count == 0);
    char *s = unified(&a, &b, &d, "one", "two", 3);
    CHECK(strcmp(s, "Binary files one and two differ\n") == 0);
    free(s); le_diff_free(&d); le_diff_text_free(&b);
    CHECK(le_diff_text_parse(&b, bytes, sizeof(bytes), error, sizeof(error)) == 0);
    d = compare(&a, &b, NULL); CHECK(!d.different);
    le_diff_free(&d); le_diff_text_free(&a); le_diff_text_free(&b);
    CHECK(le_diff_text_parse(&a, "", LE_DIFF_MAX_BYTES + 1, error, sizeof(error)) != 0);
    CHECK(!a.raw && !a.lines);
    CHECK(le_diff_text_parse(&a, NULL, 0, error, sizeof(error)) == 0 && a.count == 0);
    le_diff_text_free(&a);
    char *many = (char *)malloc(LE_DIFF_MAX_LINES + 1); CHECK(many != NULL);
    memset(many, '\n', LE_DIFF_MAX_LINES + 1);
    CHECK(le_diff_text_parse(&a, many, LE_DIFF_MAX_LINES + 1, error, sizeof(error)) != 0);
    CHECK(!a.raw && !a.lines); free(many);
}
static void bounded_fallback(void) {
    size_t count = 5000;
    char *as = (char *)malloc(2 * count + 1), *bs = (char *)malloc(2 * count + 1);
    CHECK(as && bs);
    for (size_t i = 0; i < count; i++) { as[2 * i] = 'a'; bs[2 * i] = 'b'; as[2 * i + 1] = bs[2 * i + 1] = '\n'; }
    as[2 * count] = bs[2 * count] = 0;
    LE_DiffText a = text(as), b = text(bs);
    LE_Diff d = compare(&a, &b, NULL);
    CHECK(d.fallback && d.different && d.hunk_count == 1);
    check_rows(&a, &b, &d);
    le_diff_free(&d); le_diff_text_free(&a); le_diff_text_free(&b); free(as); free(bs);
}
static void sparse_large(void) {
    size_t count = 100000, size = count * 16 + 1;
    char *as = (char *)malloc(size), *bs = (char *)malloc(size); CHECK(as && bs);
    size_t used = 0;
    for (size_t i = 0; i < count; i++) used += (size_t)snprintf(as + used, size - used, "line %07zu\n", i);
    memcpy(bs, as, used + 1);
    bs[13 * 50000 + 5] = '9';
    LE_DiffText a = text(as), b = text(bs); LE_Diff d = compare(&a, &b, NULL);
    CHECK(d.different && !d.fallback && d.hunk_count == 1 && d.count == count);
    check_rows(&a, &b, &d);
    le_diff_free(&d); le_diff_text_free(&a); le_diff_text_free(&b); free(as); free(bs);
}
int main(void) {
    exact("", "", 3, "");
    exact("a\n", "a\n", 3, "");
    exact("", "a\n", 3, "--- a\n+++ b\n@@ -0,0 +1 @@\n+a\n");
    exact("a\n", "", 3, "--- a\n+++ b\n@@ -1 +0,0 @@\n-a\n");
    exact("head\nold\ntail\n", "head\nnew\ntail\n", 3,
          "--- a\n+++ b\n@@ -1,3 +1,3 @@\n head\n-old\n+new\n tail\n");
    exact("a\nb\nc\n", "a\nx\ny\nc\n", 0,
          "--- a\n+++ b\n@@ -2 +2,2 @@\n-b\n+x\n+y\n");
    exact("a\n", "a", 3,
          "--- a\n+++ b\n@@ -1 +1 @@\n-a\n+a\n\\ No newline at end of file\n");
    exact("a", "a\n", 3,
          "--- a\n+++ b\n@@ -1 +1 @@\n-a\n\\ No newline at end of file\n+a\n");
    exact("a\r\n", "a\n", 3,
          "--- a\n+++ b\n@@ -1 +1 @@\n-a\r\n+a\n");
    exact("\xef\xbb\xbf" "a\n", "a\n", 3,
          "--- a\n+++ b\n@@ -1 +1 @@\n-\xef\xbb\xbf" "a\n+a\n");
    exact("a\nb\nc\nd\ne\nf\ng\n", "A\nb\nc\nd\ne\nf\nG\n", 1,
          "--- a\n+++ b\n@@ -1,2 +1,2 @@\n-a\n+A\n b\n@@ -6,2 +6,2 @@\n f\n-g\n+G\n");
    exact("a\nb\nc\nd\n", "A\nb\nc\nD\n", 1,
          "--- a\n+++ b\n@@ -1,4 +1,4 @@\n-a\n+A\n b\n c\n-d\n+D\n");
    LE_DiffText a = text("x\n"), b = text("y\n");
    LE_Diff d = compare(&a, &b, NULL);
    char *s = unified(&a, &b, &d, "a\033[0m", "b file", 0);
    CHECK(strncmp(s, "--- \"a\\033[0m\"\n+++ \"b file\"\n", strlen("--- \"a\\033[0m\"\n+++ \"b file\"\n")) == 0);
    free(s); le_diff_free(&d); le_diff_text_free(&a); le_diff_text_free(&b);
    options(); binary_and_limits(); random_oracle(); bounded_fallback(); sparse_large();
    printf("LikeEditDiffTests passed %lu checks (6,000 randomized LCS oracles)\n", checks);
    return 0;
}
