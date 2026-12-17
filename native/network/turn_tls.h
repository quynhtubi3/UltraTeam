#pragma once
#include <stddef.h>
#ifdef __cplusplus
extern "C" {
#endif
// Aggregate diagnostic for the isolated one-stream-per-port test process.
void nova_tls_probe_status(unsigned port,unsigned *stage,unsigned *requests,unsigned *reply,unsigned *error);
void *nova_tls_open(unsigned port);
void nova_tls_close(void *handle);
int nova_tls_send(void *handle, const char *data, size_t length);
int nova_tls_receive(void *handle, char *out, size_t capacity);
#ifdef __cplusplus
}
#endif
