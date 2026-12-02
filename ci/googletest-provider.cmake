# Makes googletest available for the cxx tests with CMake's own diagnostics
# from googletest's CMake files shown as warnings, not errors, while
# googletest alone is configured.
#
# ci/build-package-requirements.ps1 configures each engine with
# -Werror=deprecated and -Werror=dev (-Werror=author on CMake 4.4 and later),
# and names this file in CMAKE_PROJECT_TOP_LEVEL_INCLUDES. The cxx submodule
# fetches googletest 1.12.1, whose CMake files predate both settings.
#
# On CMake older than 4.0, googletest's request for CMake 3.5 is reported as
# deprecated. cxx sets CMAKE_POLICY_VERSION_MINIMUM around googletest for
# that, but only CMake 4.0 and later read it. So this provider turns
# CMAKE_ERROR_DEPRECATED off while googletest is added and turns it back on
# after. CMake 4.4 warns when CMAKE_ERROR_DEPRECATED is read at all, so later
# versions leave it alone.
#
# On CMake 4.4 and later, googletest's include_directories calls raise the
# non-target-directive author diagnostic. A diagnostic setting made around
# the call to FetchContent_MakeAvailable does not reach the directory it adds,
# so the provider wraps FetchContent's own add_subdirectory step instead: it
# pushes the diagnostic state, demotes author diagnostics to warnings, adds
# googletest, and pops the state, then puts the step back.
#
# Everything else in the build keeps these diagnostics as errors.

macro(fiftyone_provide_dependency method name)
    if ("${name}" STREQUAL "googletest" AND CMAKE_VERSION VERSION_LESS 4.0)
        if (CMAKE_ERROR_DEPRECATED)
            set(CMAKE_ERROR_DEPRECATED FALSE CACHE INTERNAL "")
            # Called from the provider, FetchContent adds googletest itself.
            FetchContent_MakeAvailable(googletest)
            set(CMAKE_ERROR_DEPRECATED TRUE CACHE INTERNAL "")
        endif()
    endif()
    if ("${name}" STREQUAL "googletest" AND
            CMAKE_VERSION VERSION_GREATER_EQUAL 4.4)
        macro(__FetchContent_MakeAvailable_add_subdirectory args_var)
            cmake_diagnostic(PUSH)
            cmake_diagnostic(DEMOTE CMD_AUTHOR WARN)
            add_subdirectory(${${args_var}})
            cmake_diagnostic(POP)
        endmacro()
        FetchContent_MakeAvailable(googletest)
        macro(__FetchContent_MakeAvailable_add_subdirectory args_var)
            add_subdirectory(${${args_var}})
        endmacro()
    endif()
endmacro()

cmake_language(SET_DEPENDENCY_PROVIDER fiftyone_provide_dependency
    SUPPORTED_METHODS FETCHCONTENT_MAKEAVAILABLE_SERIAL)
