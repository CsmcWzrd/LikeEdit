cmake_minimum_required(VERSION 3.16)
project(conio VERSION 1.0.0 LANGUAGES C)

include(GNUInstallDirs)
include(CMakePackageConfigHelpers)
include(CTest)
option(CONIO_BUILD_EXAMPLES "Build interactive examples" ON)
option(CONIO_BUILD_SHARED "Build a shared library rather than static" ON)
option(CONIO_ENABLE_TESTS "Build tests" ON)

# Use pkg-config's wide-character ncurses when available. Older macOS and
# other Unix platforms can fall back to CMake's Curses finder.
find_package(PkgConfig QUIET)
if(PkgConfig_FOUND)
  pkg_check_modules(NCURSESW QUIET IMPORTED_TARGET ncursesw)
endif()
if(NOT NCURSESW_FOUND)
  set(CURSES_NEED_NCURSES TRUE)
  set(CURSES_NEED_WIDE TRUE)
  find_package(Curses QUIET)
  if(NOT CURSES_FOUND)
    unset(CURSES_NEED_WIDE)
    find_package(Curses REQUIRED)
  endif()
endif()

if(CONIO_BUILD_SHARED)
  add_library(conio SHARED src/conio.c)
  target_compile_definitions(conio PRIVATE CONIO_BUILD_SHARED=1)
else()
  add_library(conio STATIC src/conio.c)
endif()
add_library(conio::conio ALIAS conio)
set_target_properties(conio PROPERTIES
  OUTPUT_NAME conio
  VERSION ${PROJECT_VERSION} SOVERSION ${PROJECT_VERSION_MAJOR}
  C_STANDARD 99 C_STANDARD_REQUIRED YES
  C_VISIBILITY_PRESET hidden VISIBILITY_INLINES_HIDDEN YES
  POSITION_INDEPENDENT_CODE YES)

target_include_directories(conio PUBLIC
  $<BUILD_INTERFACE:${CMAKE_CURRENT_SOURCE_DIR}/include>
  $<INSTALL_INTERFACE:${CMAKE_INSTALL_INCLUDEDIR}>)
if(NCURSESW_FOUND)
  target_link_libraries(conio PRIVATE PkgConfig::NCURSESW)
else()
  target_include_directories(conio PRIVATE ${CURSES_INCLUDE_DIRS})
  target_link_libraries(conio PRIVATE ${CURSES_LIBRARIES})
endif()
if(CMAKE_C_COMPILER_ID MATCHES "GNU|Clang|AppleClang")
  target_compile_options(conio PRIVATE -Wall -Wextra -Wpedantic)
endif()

if(CONIO_BUILD_EXAMPLES)
  add_executable(conio_demo examples/demo.c)
  target_link_libraries(conio_demo PRIVATE conio::conio)
  add_executable(conio_legacy_demo examples/legacy_demo.c)
  target_link_libraries(conio_legacy_demo PRIVATE conio::conio)
endif()
if(BUILD_TESTING AND CONIO_ENABLE_TESTS)
  add_executable(conio_smoke tests/smoke.c)
  target_link_libraries(conio_smoke PRIVATE conio::conio)
  find_package(Python3 COMPONENTS Interpreter QUIET)
  if(Python3_Interpreter_FOUND AND UNIX)
    add_test(NAME conio_terminal_smoke
      COMMAND ${Python3_EXECUTABLE} ${CMAKE_CURRENT_SOURCE_DIR}/tests/run_pty.py
       $<TARGET_FILE:conio_smoke>)
    set_tests_properties(conio_terminal_smoke PROPERTIES TIMEOUT 15)
  else()
    add_test(NAME conio_terminal_smoke COMMAND conio_smoke)
    set_tests_properties(conio_terminal_smoke PROPERTIES SKIP_RETURN_CODE 77)
  endif()
endif()

install(TARGETS conio EXPORT conioTargets
  RUNTIME DESTINATION ${CMAKE_INSTALL_BINDIR}
  LIBRARY DESTINATION ${CMAKE_INSTALL_LIBDIR}
  ARCHIVE DESTINATION ${CMAKE_INSTALL_LIBDIR})
install(FILES include/conio.h DESTINATION ${CMAKE_INSTALL_INCLUDEDIR})
install(FILES docs/conio.3 DESTINATION ${CMAKE_INSTALL_MANDIR}/man3)
install(EXPORT conioTargets NAMESPACE conio:: DESTINATION ${CMAKE_INSTALL_LIBDIR}/cmake/conio)
if(NOT CONIO_BUILD_SHARED)
  set(CONIO_STATIC_PACKAGE TRUE)
else()
  set(CONIO_STATIC_PACKAGE FALSE)
endif()
configure_package_config_file(cmake/conioConfig.cmake.in
  ${CMAKE_CURRENT_BINARY_DIR}/conioConfig.cmake
  INSTALL_DESTINATION ${CMAKE_INSTALL_LIBDIR}/cmake/conio)
write_basic_package_version_file(${CMAKE_CURRENT_BINARY_DIR}/conioConfigVersion.cmake
  VERSION ${PROJECT_VERSION} COMPATIBILITY SameMajorVersion)
install(FILES ${CMAKE_CURRENT_BINARY_DIR}/conioConfig.cmake
  ${CMAKE_CURRENT_BINARY_DIR}/conioConfigVersion.cmake
  DESTINATION ${CMAKE_INSTALL_LIBDIR}/cmake/conio)
if(NCURSESW_FOUND)
  set(CONIO_PC_NCURSES_LIBS "${NCURSESW_LDFLAGS}")
else()
  set(CONIO_PC_NCURSES_LIBS "${CURSES_LIBRARIES}")
endif()
string(REPLACE ";" " " CONIO_PC_NCURSES_LIBS "${CONIO_PC_NCURSES_LIBS}")
configure_file(cmake/conio.pc.in ${CMAKE_CURRENT_BINARY_DIR}/conio.pc @ONLY)
install(FILES ${CMAKE_CURRENT_BINARY_DIR}/conio.pc
  DESTINATION ${CMAKE_INSTALL_LIBDIR}/pkgconfig)
