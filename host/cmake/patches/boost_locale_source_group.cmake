# MyG MobileMonitor: Boost 1.89 Boost.Locale CMakeLists düzeltmesi.
# Yeni CMake (4.x) "include/boost/locale.hpp" dosyası "include/boost/locale" ağacının altında olmadığı için
# source_group(TREE ...) satırında hata veriyor. Dosyayı ağaç listesinden çıkarıyoruz (yalnızca IDE gruplaması etkilenir).
# FetchContent PATCH_COMMAND olarak Boost kaynak kökünde çalışır; tekrar çalıştırılması zararsızdır.
set(_file "libs/locale/CMakeLists.txt")
if(NOT EXISTS "${_file}")
  return()
endif()
file(READ "${_file}" _content)
string(FIND "${_content}" "MYG_PATCH_LOCALE_SOURCE_GROUP" _done)
if(NOT _done EQUAL -1)
  return()
endif()
set(_old [=[source_group(TREE "${CMAKE_CURRENT_SOURCE_DIR}/include/boost/locale" PREFIX "headers" FILES ${sources_inc})]=])
set(_new [=[list(FILTER sources_inc EXCLUDE REGEX "include/boost/locale\\.hpp$") # MYG_PATCH_LOCALE_SOURCE_GROUP
source_group(TREE "${CMAKE_CURRENT_SOURCE_DIR}/include/boost/locale" PREFIX "headers" FILES ${sources_inc})]=])
string(REPLACE "${_old}" "${_new}" _content "${_content}")
file(WRITE "${_file}" "${_content}")
message(STATUS "Boost.Locale source_group yaması uygulandı")
