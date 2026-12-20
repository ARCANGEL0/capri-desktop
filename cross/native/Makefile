CC ?= cc
CFLAGS ?= -O2

capri-input: capri-input.c session.c textmap.c session.h virtual-pointer.c virtual-keyboard.c virtual-pointer.h virtual-keyboard.h
	$(CC) $(CFLAGS) -std=c11 -Wall -Wextra -Werror -o $@ capri-input.c session.c textmap.c virtual-pointer.c virtual-keyboard.c $$(pkg-config --cflags --libs wayland-client xkbcommon xcb) -lm

capri-eyes: capri-eyes.c image-capture-source.c image-copy-capture.c foreign-toplevel-list.c image-capture-source.h image-copy-capture.h
	$(CC) $(CFLAGS) -std=c11 -Wall -Wextra -Werror -o $@ capri-eyes.c image-capture-source.c image-copy-capture.c foreign-toplevel-list.c $$(pkg-config --cflags --libs wayland-client)

capri-idle: capri-idle.c idle-notify.c idle-notify.h
	$(CC) $(CFLAGS) -std=c11 -Wall -Wextra -Werror -o $@ capri-idle.c idle-notify.c $$(pkg-config --cflags --libs wayland-client)

.PHONY: clean
clean:
	rm -f capri-input capri-idle capri-eyes
