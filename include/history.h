#ifndef LIKEEDIT_HISTORY_H
#define LIKEEDIT_HISTORY_H

#include <stddef.h>
#include <stdint.h>
#include <stdio.h>

#define LE_HISTORY_MAX_ENTRIES ((size_t)8192u)
#define LE_HISTORY_MAX_PATH_BYTES ((size_t)32768u)
#define LE_HISTORY_MAX_STORE_BYTES ((size_t)64u * 1024u * 1024u)

typedef struct {
    char *path;                 /* Owned, normalized absolute UTF-8 pathname. */
    uint64_t last_opened;       /* Unix epoch seconds; order is authoritative. */
} LE_HistoryEntry;

typedef struct {
    LE_HistoryEntry *entries;   /* Most recently opened first. */
    size_t count;
} LE_History;

void le_history_init(LE_History *history);
void le_history_free(LE_History *history);

/* NULL store_path selects the per-user default, honoring the optional
 * LIKEEDIT_HISTORY_FILE override. Returned path strings are malloc-owned.
 * Default paths must be absolute. A custom store path may be relative.
 */
int le_history_default_path(char **out, char *error, size_t error_size);
int le_history_canonicalize(const char *file_path, char **out,
                            char *error, size_t error_size);

/* Initialize history before loading. On failure its previous contents remain
 * untouched. Missing store means empty history. Stale file entries remain in
 * the list; recording a file requires it to exist and be a regular file.
 */
int le_history_load(LE_History *history, const char *store_path,
                    char *error, size_t error_size);

/* Read-modify-write under an interprocess lock. Successful calls persist before
 * returning. Recording validates the latest store and never replaces corrupt
 * contents. Explicit clear also recovers a corrupt store by writing valid empty
 * history immediately. Neither operation follows a linked/unsupported store.
 * The lock file is intentionally retained.
 */
int le_history_record(const char *store_path, const char *file_path,
                      char *error, size_t error_size);
int le_history_clear(const char *store_path, char *error, size_t error_size);

/* Memory-only MRU operation for import/testing. Input must already be normalized
 * absolute UTF-8. Does not touch the filesystem. Deduplicates and evicts the
 * oldest entry on insertion number 8193. Failure leaves history unchanged.
 */
int le_history_insert(LE_History *history, const char *canonical_path,
                      uint64_t last_opened, char *error, size_t error_size);

/* Bounded immutable GUI snapshot; also the on-disk format. Does not close the
 * stream. Caller creates a private file and checks fflush/fclose. Header is
 * little-endian <8sIIQ>: "LEHIST1\0", version=1, count, payload size. Records are
 * <IQ> path byte length, epoch seconds, followed by UTF-8 path bytes (no NUL).
 * A little-endian uint32 CRC32/IEEE covers the header and payload. Empty file
 * format is 28 bytes. Exact EOF, UTF-8, duplicate paths and bounds are checked
 * when reading; total bytes <=64 MiB, paths <=32768 bytes, count <=8192.
 */
int le_history_write_snapshot(FILE *stream, const LE_History *history,
                              char *error, size_t error_size);

#endif
