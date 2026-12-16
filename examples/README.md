# Examples

From the project root:

```sh
./likeedit -d examples/before/sample.c examples/after/sample.c
./likeedit -d examples/before examples/after
./likeedit -d --brief examples/before examples/after
```

The directory comparison includes hidden and nested identical files, one-sided text files, changed C code, and one-sided empty directories. Exit code 1 is expected.
