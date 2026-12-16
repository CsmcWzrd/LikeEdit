# Python 3.4 history-helper compatibility validation

Validated on 15 December 2026. This is test infrastructure outside the shipped
LikeEdit source and binaries. It is not a bundled Python runtime.

## Application changes

The canonical `LikeEdit-1.4.0/ui/history_window.py` now uses Python 3.4-compatible
syntax and standard-library calls. Its immutable history-entry type uses
`collections.namedtuple`; string interpolation uses `str.format`; selection IDs
are checked as ASCII decimal digits; Tk variable tracing uses `trace_add` when
available and `trace("w")` on older Python. Snapshot input accepts `pathlib.Path`
arguments before Python added the `os.PathLike` protocol. The checksummed input
snapshot and uint32 output selection protocol are unchanged.

New `LikeEdit-1.4.0/tests/test_history_python34.py` is itself compatible with
Python 3.4. The release owner integrated it into the common Python test driver
and build-system test lists.

## Actual older interpreter

Downloaded the official CPython source archive:

- URL: <https://www.python.org/ftp/python/3.4.10/Python-3.4.10.tgz>
- Bytes: 19,684,498
- SHA-256: `217757699249ab432571b381386d441e12b433100ab5f908051fcb7cced2539d`

Built CPython 3.4.10 locally using GCC 14.2.0. Because the current host glibc
exports a function named `sinpi` that did not exist in the old CPython build
environment, the disposable runtime's private `Modules/mathmodule.c` helper
was renamed to `_Py34_sinpi` and its math extension rebuilt. This is solely a
modern-host build fix to the validation interpreter, not a LikeEdit change.

The `_tkinter` extension was built from the same CPython source against the
host's installed Tcl/Tk 8.6 libraries. Official Tcl/Tk 8.6.16 public headers and
X.Org/NetBSD public X11 headers were downloaded into the scratch `tcl-headers`
directory because system development headers were absent. The actual Tcl
interpreter reports `8.6.16`. Python 3.4's `StringVar` has no `trace_add` method;
the passing notification test therefore executes the helper's legacy `trace`
branch on a real Tcl interpreter.

No display was available. The desktop-window test was explicitly skipped.
This validation does not claim Fedora 22 native execution, a Fedora desktop
test, or compatibility of the disposable interpreter's modern glibc binary
with Fedora 22.

## Results

| Invocation | Result | Evidence |
| --- | --- | --- |
| CPython 3.4.10: `tests/run_python_tests.py /workspace/scratch/be6a607e15e3/build-release/likeedit` | Driver exits 0; 8 compatibility checks pass; 1 desktop check skips. The driver explicitly skips newer full Python suites. | `test-driver-python34.log` |
| Python 3.12.16: `tests/test_history_python34.py` | 8 compatibility checks pass; 1 desktop check skips | `test-helper-python312.log` |
| Python 3.12.16: `tests/test_history_gui.py --headless` | All 21 existing helper/model checks pass | `test-gui-model-python312.log` |

The compatibility checks cover 8,192 records; Unicode paths and case folding;
pathlib and byte filename arguments; snapshot checksum damage; retained record
identity after filtering duplicate filenames; immutable entries; invalid record
IDs; display escaping; subprocess failure protocol; and actual Tcl write
notifications. The desktop check, when a permitted display is available, opens
the real window, filters a Unicode filename, and checks the selected original
record and result protocol.
