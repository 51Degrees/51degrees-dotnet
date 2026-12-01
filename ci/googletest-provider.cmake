# Makes googletest available for the cxx tests with CMake's deprecation
# errors turned off while googletest alone is configured.
#
# ci/build-package-requirements.ps1 configures each engine with
# -Werror=deprecated and names this file in CMAKE_PROJECT_TOP_LEVEL_INCLUDES.
# The cxx submodule fetches googletest 1.12.1, whose CMakeLists.txt files ask
# for CMake 3.5, and CMake 3.31 reports that as deprecated. cxx sets
# CMAKE_POLICY_VERSION_MINIMUM around googletest for that, but only CMake 4.0
# and later read it. So on an older CMake this provider turns
# CMAKE_ERROR_DEPRECATED off while googletest is added and turns it back on
# after, and the deprecation shows as a warning. Everything else in the build
# keeps deprecations as errors. CMake 4.4 warns when
# CMAKE_ERROR_DEPRECATED is read at all, so on CMake 4.0 and later the
# provider does not touch it and leaves googletest to FetchContent.

macro(fiftyone_provide_dependency method name)
    if ("${name}" STREQUAL "googletest" AND CMAKE_VERSION VERSION_LESS 4.0)
        if (CMAKE_ERROR_DEPRECATED)
            set(CMAKE_ERROR_DEPRECATED FALSE CACHE INTERNAL "")
            # Called from the provider, FetchContent adds googletest itself.
            FetchContent_MakeAvailable(googletest)
            set(CMAKE_ERROR_DEPRECATED TRUE CACHE INTERNAL "")
        endif()
    endif()
endmacro()

cmake_language(SET_DEPENDENCY_PROVIDER fiftyone_provide_dependency
    SUPPORTED_METHODS FETCHCONTENT_MAKEAVAILABLE_SERIAL)
