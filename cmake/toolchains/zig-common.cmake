# Configure with -DLIKEEDIT_ZIG=/absolute/path/to/zig when it is not on PATH.
# Cross-built binary releases, including PE manifests and ABI audits, use
# packaging/build_binaries.py. These toolchains support CMake Linux builds.
if(NOT LIKEEDIT_ZIG)
  find_program(LIKEEDIT_ZIG NAMES zig)
  if(NOT LIKEEDIT_ZIG)
    message(FATAL_ERROR "Zig was not found; set -DLIKEEDIT_ZIG=/absolute/path/to/zig")
  endif()
endif()
set(CMAKE_C_COMPILER "${LIKEEDIT_ZIG};cc;-target;${LIKEEDIT_ZIG_TARGET};-mcpu=baseline")
set(CMAKE_C_FLAGS_INIT "-fPIE")
set(CMAKE_EXE_LINKER_FLAGS_INIT "-pie -Wl,-z,relro,-z,now")
set(CMAKE_TRY_COMPILE_PLATFORM_VARIABLES LIKEEDIT_ZIG LIKEEDIT_ZIG_TARGET)
