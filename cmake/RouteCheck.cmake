# Separate operator-only binary. Never add the fault injector to the desktop
# engine, the shared library, the vendor checkout or the default build.
set(route_dir "${PROJECT_SOURCE_DIR}/tools/ThreeTView.RouteCheck")
file(READ "${CMAKE_BINARY_DIR}/generated/icetransport.cpp" route_ice)
set(route_send "return juice_send_diffserv(mAgent.get(),")
set(route_recv "void IceTransport::RecvCallback(juice_agent_t *, const char *data, size_t size, void *user_ptr) {")
foreach(marker IN ITEMS "${route_send}" "${route_recv}")
  string(FIND "${route_ice}" "${marker}" pos)
  if(pos EQUAL -1)
    message(FATAL_ERROR "Unexpected ICE adapter in route diagnostic")
  endif()
endforeach()
string(REPLACE "${route_send}" "if (route_check::discard()) return true;\n\t${route_send}" route_ice "${route_ice}")
string(REPLACE "${route_recv}" "${route_recv}\n\tif (route_check::discard()) return;" route_ice "${route_ice}")
set(route_source "${CMAKE_BINARY_DIR}/generated/route_ice.cpp")
file(GENERATE OUTPUT "${route_source}" CONTENT "#include \"route_gap.h\"\n${route_ice}")
add_library(ThreeTView.RouteIce OBJECT EXCLUDE_FROM_ALL "${route_source}")
target_include_directories(ThreeTView.RouteIce PRIVATE "${route_dir}" "$<TARGET_PROPERTY:datachannel-static,INCLUDE_DIRECTORIES>")
target_compile_definitions(ThreeTView.RouteIce PRIVATE "$<TARGET_PROPERTY:datachannel-static,COMPILE_DEFINITIONS>")
set_target_properties(ThreeTView.RouteIce PROPERTIES CXX_STANDARD 17)
# Restrict local pair creation as well as advertised candidates. Otherwise
# a direct check can win via peer-reflexive discovery with a normal Viewer.
# Only the two relay legs of this diagnostic configure a TURN server.
file(READ "${CMAKE_BINARY_DIR}/generated/agent.c" route_agent)
set(route_pair "if (agent_add_candidate_pair(agent, NULL, remote))")
string(FIND "${route_agent}" "${route_pair}" pos)
if(pos EQUAL -1)
  message(FATAL_ERROR "Unexpected libjuice pair construction for route diagnostic")
endif()
string(REPLACE "${route_pair}" "if (agent->config.turn_servers_count == 0 && agent_add_candidate_pair(agent, NULL, remote))"
       route_agent "${route_agent}")
set(route_agent_source "${CMAKE_BINARY_DIR}/generated/route_agent.c")
file(GENERATE OUTPUT "${route_agent_source}" CONTENT "${route_agent}")
unset(route_agent)
add_library(ThreeTView.RouteAgent OBJECT EXCLUDE_FROM_ALL "${route_agent_source}")
target_include_directories(ThreeTView.RouteAgent PRIVATE "$<TARGET_PROPERTY:juice-static,INCLUDE_DIRECTORIES>")
target_compile_definitions(ThreeTView.RouteAgent PRIVATE "$<TARGET_PROPERTY:juice-static,COMPILE_DEFINITIONS>")
set_target_properties(ThreeTView.RouteAgent PROPERTIES C_STANDARD 11)
add_executable(ThreeTView.RouteEngine EXCLUDE_FROM_ALL
  $<TARGET_OBJECTS:ThreeTView.RouteAgent>
  $<TARGET_OBJECTS:ThreeTView.RouteIce> native/network/dpi.manifest native/network/main.cpp
  native/network/transport.cpp native/network/signaling.cpp native/network/media.cpp)
target_include_directories(ThreeTView.RouteEngine PRIVATE "${route_dir}" "${NOVA_RTC_ROOT}/deps/json/single_include")
target_compile_definitions(ThreeTView.RouteEngine PRIVATE NOVA_ROUTE_CHECK NOVA_TURN_TLS_PILOT RTC_STATIC NOVA_ICE_UDP_ONLY=1)
target_compile_options(ThreeTView.RouteEngine PRIVATE /W4 /EHsc /permissive-)
target_link_libraries(ThreeTView.RouteEngine PRIVATE nova_media datachannel-static winhttp crypt32 bcrypt advapi32)
add_executable(ThreeTView.RouteCheckTests EXCLUDE_FROM_ALL
  $<TARGET_OBJECTS:ThreeTView.RouteAgent>
  $<TARGET_OBJECTS:ThreeTView.RouteIce> "${route_dir}/route_tests.cpp")
target_include_directories(ThreeTView.RouteCheckTests PRIVATE "${route_dir}" "${NOVA_RTC_ROOT}/deps/json/single_include")
target_compile_definitions(ThreeTView.RouteCheckTests PRIVATE NOVA_TURN_TLS_PILOT RTC_STATIC NOVA_ICE_UDP_ONLY=1)
target_link_libraries(ThreeTView.RouteCheckTests PRIVATE nova_media datachannel-static bcrypt)
unset(route_ice)
