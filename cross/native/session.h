#ifndef CAPRI_SESSION_H
#define CAPRI_SESSION_H
#include <signal.h>
#include <stddef.h>
#include <stdint.h>
#include <wayland-client.h>

struct zwlr_virtual_pointer_manager_v1;
struct zwp_virtual_keyboard_manager_v1;

int session(struct wl_display *display,struct zwlr_virtual_pointer_manager_v1 *pointers,struct zwp_virtual_keyboard_manager_v1 *keyboards,struct wl_seat *seat,int argc,char **argv,volatile sig_atomic_t *stopped);
int text_keymap(const unsigned char *bytes,size_t size,uint32_t codes[512],size_t *length,uint32_t unique[240],size_t *unique_count);
char *keymap_source(const uint32_t *unique,size_t unique_count);

#endif
