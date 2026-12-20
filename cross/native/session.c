#define _GNU_SOURCE
/* One long-lived pair of virtual devices for a whole job: absolute and relative
 * pointer motion, button and key holds, chords and text, one line command at a
 * time. Every command is answered with OK or ERR. Closing stdin, a signal, or two
 * seconds without a command while anything is held releases everything. */
#include <wayland-client.h>
#include <xkbcommon/xkbcommon.h>
#include <linux/input-event-codes.h>
#include <sys/mman.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <strings.h>
#include <stdio.h>
#include <unistd.h>
#include <poll.h>
#include <math.h>
#include <time.h>
#include "virtual-pointer.h"
#include "virtual-keyboard.h"
#include "session.h"

#define HELD_MAX 32

static struct wl_display *display;
static struct zwlr_virtual_pointer_v1 *pointer;
static struct zwp_virtual_keyboard_v1 *keyboard;
static struct xkb_context *context;
static struct xkb_keymap *keymap;
static struct xkb_state *state;
static uint32_t held_keys[HELD_MAX], held_buttons[8];
static int key_count, button_count;
static double origin_x, origin_y, extent_w, extent_h;

static uint32_t now_ms(void){struct timespec t;clock_gettime(CLOCK_MONOTONIC,&t);return (uint32_t)((uint64_t)t.tv_sec*1000+t.tv_nsec/1000000);}

static int upload(struct xkb_keymap *map) {
 char *text=xkb_keymap_get_as_string(map,XKB_KEYMAP_FORMAT_TEXT_V1);if(!text)return -1;
 int fd=memfd_create("capri-session-keymap",MFD_CLOEXEC);if(fd<0){free(text);return -1;}
 size_t bytes=strlen(text)+1;int ok=write(fd,text,bytes)==(ssize_t)bytes;free(text);
 if(ok)zwp_virtual_keyboard_v1_keymap(keyboard,WL_KEYBOARD_KEYMAP_FORMAT_XKB_V1,fd,(uint32_t)bytes);
 close(fd);wl_display_roundtrip(display);return ok?0:-1;
}

static void send_modifiers(void) {
 zwp_virtual_keyboard_v1_modifiers(keyboard,xkb_state_serialize_mods(state,XKB_STATE_MODS_DEPRESSED),xkb_state_serialize_mods(state,XKB_STATE_MODS_LATCHED),xkb_state_serialize_mods(state,XKB_STATE_MODS_LOCKED),xkb_state_serialize_layout(state,XKB_STATE_LAYOUT_EFFECTIVE));
}

static void key_event(uint32_t evdev,int down) {
 zwp_virtual_keyboard_v1_key(keyboard,now_ms(),evdev,down?WL_KEYBOARD_KEY_STATE_PRESSED:WL_KEYBOARD_KEY_STATE_RELEASED);
 xkb_state_update_key(state,evdev+8,down?XKB_KEY_DOWN:XKB_KEY_UP);send_modifiers();wl_display_roundtrip(display);
}

static int find_key(const char *name,uint32_t *evdev) {
 static const struct { const char *alias, *sym; } aliases[]={{"CTRL","Control_L"},{"CONTROL","Control_L"},{"ALT","Alt_L"},{"SHIFT","Shift_L"},{"SUPER","Super_L"},{"META","Super_L"},{"ENTER","Return"},{"RETURN","Return"},{"ESC","Escape"},{"ESCAPE","Escape"},{"TAB","Tab"},{"SPACE","space"},{"BACKSPACE","BackSpace"},{"DELETE","Delete"},{"UP","Up"},{"DOWN","Down"},{"LEFT","Left"},{"RIGHT","Right"},{"HOME","Home"},{"END","End"},{"PAGEUP","Prior"},{"PAGEDOWN","Next"},{"MINUS","minus"},{"PLUS","plus"},{"EQUAL","equal"}};
 const char *sym=name;
 for(size_t i=0;i<sizeof(aliases)/sizeof(aliases[0]);i++)if(!strcasecmp(name,aliases[i].alias)){sym=aliases[i].sym;break;}
 xkb_keysym_t want=xkb_keysym_from_name(sym,XKB_KEYSYM_NO_FLAGS);
 if(want==XKB_KEY_NoSymbol)want=xkb_keysym_from_name(sym,XKB_KEYSYM_CASE_INSENSITIVE);
 if(want==XKB_KEY_NoSymbol)return -1;
 xkb_keysym_t lower=xkb_keysym_to_lower(want);
 for(xkb_keycode_t code=xkb_keymap_min_keycode(keymap);code<=xkb_keymap_max_keycode(keymap);code++) {
  const xkb_keysym_t *syms;int n=xkb_keymap_key_get_syms_by_level(keymap,code,0,0,&syms);
  for(int i=0;i<n;i++)if(syms[i]==want||syms[i]==lower){if(code<8)continue;*evdev=code-8;return 0;}
 }
 return -1;
}

static int is_held(uint32_t *list,int count,uint32_t value){for(int i=0;i<count;i++)if(list[i]==value)return i;return -1;}

static int press_key(uint32_t evdev) {
 if(is_held(held_keys,key_count,evdev)>=0)return 0;
 if(key_count>=HELD_MAX)return -1;
 held_keys[key_count++]=evdev;key_event(evdev,1);return 0;
}

static void lift_key(uint32_t evdev) {
 int at=is_held(held_keys,key_count,evdev);if(at<0)return;
 held_keys[at]=held_keys[--key_count];key_event(evdev,0);
}

static int button_code(const char *name,uint32_t *code) {
 if(!strcasecmp(name,"left"))*code=BTN_LEFT;else if(!strcasecmp(name,"right"))*code=BTN_RIGHT;else if(!strcasecmp(name,"middle"))*code=BTN_MIDDLE;else return -1;
 return 0;
}

static void button_event(uint32_t code,int down) {
 zwlr_virtual_pointer_v1_button(pointer,now_ms(),code,down?WL_POINTER_BUTTON_STATE_PRESSED:WL_POINTER_BUTTON_STATE_RELEASED);
 zwlr_virtual_pointer_v1_frame(pointer);wl_display_roundtrip(display);
}

static void release_all(void) {
 while(button_count>0)button_event(held_buttons[--button_count],0);
 while(key_count>0){uint32_t evdev=held_keys[--key_count];key_event(evdev,0);}
}

/* The super key held together with Escape ends a Hyprland session on many setups. */
static int forbidden(uint32_t evdev) {
 if(evdev!=KEY_ESC)return 0;
 for(int i=0;i<key_count;i++)if(held_keys[i]==KEY_LEFTMETA||held_keys[i]==KEY_RIGHTMETA)return 1;
 return 0;
}

static int chord(char *spec) {
 uint32_t keys[8];int n=0;
 for(char *part=strtok(spec,"+");part&&n<8;part=strtok(NULL,"+")){if(find_key(part,&keys[n])<0)return -1;n++;}
 if(n<1)return -1;
 for(int i=0;i<n-1;i++)if(press_key(keys[i])<0)return -1;
 if(forbidden(keys[n-1])){for(int i=n-2;i>=0;i--)lift_key(keys[i]);return -2;}
 key_event(keys[n-1],1);usleep(15000);key_event(keys[n-1],0);
 for(int i=n-2;i>=0;i--)lift_key(keys[i]);
 return 0;
}

static int type_text(const unsigned char *bytes,size_t size) {
 uint32_t codes[512],unique[240];size_t length=0,unique_count=0;
 if(text_keymap(bytes,size,codes,&length,unique,&unique_count)<0)return -1;
 char *source=keymap_source(unique,unique_count);if(!source)return -1;
 struct xkb_keymap *typing=xkb_keymap_new_from_string(context,source,XKB_KEYMAP_FORMAT_TEXT_V1,XKB_KEYMAP_COMPILE_NO_FLAGS);free(source);
 if(!typing)return -1;
 release_all();
 int result=upload(typing);
 for(size_t i=0;i<length&&result==0;i++){
  zwp_virtual_keyboard_v1_key(keyboard,now_ms(),codes[i],WL_KEYBOARD_KEY_STATE_PRESSED);wl_display_roundtrip(display);usleep(3000);
  zwp_virtual_keyboard_v1_key(keyboard,now_ms(),codes[i],WL_KEYBOARD_KEY_STATE_RELEASED);wl_display_roundtrip(display);
 }
 xkb_keymap_unref(typing);
 if(upload(keymap)<0)return -1;
 xkb_state_unref(state);state=xkb_state_new(keymap);send_modifiers();wl_display_roundtrip(display);
 return result;
}

static int read_line(char *line,size_t size,int wait_ms) {
 size_t at=0;struct pollfd p={.fd=STDIN_FILENO,.events=POLLIN};
 while(at+1<size) {
  int n=poll(&p,1,wait_ms);
  if(n==0)return at?-3:-2;
  if(n<0)return -1;
  unsigned char c;if(read(STDIN_FILENO,&c,1)!=1)return -1;
  if(c=='\n'){line[at]=0;return (int)at;}
  line[at++]=(char)c;wait_ms=2000;
 }
 return -1;
}

static int read_exact(unsigned char *buffer,size_t size) {
 for(size_t at=0;at<size;) {
  struct pollfd p={.fd=STDIN_FILENO,.events=POLLIN};if(poll(&p,1,2000)<=0)return -1;
  ssize_t n=read(STDIN_FILENO,buffer+at,size-at);if(n<=0)return -1;at+=(size_t)n;
 }
 return 0;
}

static int run(char *line) {
 char word[16];int used=0;if(sscanf(line,"%15s%n",word,&used)!=1)return -1;
 char *rest=line+used;while(*rest==' ')rest++;
 if(!strcmp(word,"ping"))return 0;
 if(!strcmp(word,"release")){release_all();return 0;}
 if(!strcmp(word,"move")) {
  double x,y;char extra;if(sscanf(rest,"%lf %lf %c",&x,&y,&extra)!=2||!isfinite(x)||!isfinite(y))return -1;
  x-=origin_x;y-=origin_y;if(x<0||y<0||x>extent_w||y>extent_h)return -1;
  zwlr_virtual_pointer_v1_motion_absolute(pointer,now_ms(),(uint32_t)lround(x),(uint32_t)lround(y),(uint32_t)extent_w,(uint32_t)extent_h);
  zwlr_virtual_pointer_v1_frame(pointer);wl_display_roundtrip(display);return 0;
 }
 if(!strcmp(word,"rel")) {
  double dx,dy;char extra;if(sscanf(rest,"%lf %lf %c",&dx,&dy,&extra)!=2||!isfinite(dx)||!isfinite(dy)||fabs(dx)>4000||fabs(dy)>4000)return -1;
  zwlr_virtual_pointer_v1_motion(pointer,now_ms(),wl_fixed_from_double(dx),wl_fixed_from_double(dy));
  zwlr_virtual_pointer_v1_frame(pointer);wl_display_roundtrip(display);return 0;
 }
 if(!strcmp(word,"down")||!strcmp(word,"up")||!strcmp(word,"click")) {
  uint32_t code;if(button_code(rest,&code)<0)return -1;
  int at=is_held(held_buttons,button_count,code);
  if(!strcmp(word,"down")){if(at>=0)return 0;if(button_count>=8)return -1;held_buttons[button_count++]=code;button_event(code,1);return 0;}
  if(!strcmp(word,"up")){if(at<0)return 0;held_buttons[at]=held_buttons[--button_count];button_event(code,0);return 0;}
  if(at>=0)return -1;
  button_event(code,1);usleep(20000);button_event(code,0);return 0;
 }
 if(!strcmp(word,"wheel")) {
  long dy=0,dx=0;char extra;int n=sscanf(rest,"%ld %ld %c",&dy,&dx,&extra);if(n<1||n>2||labs(dy)>1000||labs(dx)>1000||(!dy&&!dx))return -1;
  zwlr_virtual_pointer_v1_axis_source(pointer,WL_POINTER_AXIS_SOURCE_WHEEL);
  if(dy)zwlr_virtual_pointer_v1_axis(pointer,now_ms(),WL_POINTER_AXIS_VERTICAL_SCROLL,wl_fixed_from_int((int)dy));
  if(dx)zwlr_virtual_pointer_v1_axis(pointer,now_ms(),WL_POINTER_AXIS_HORIZONTAL_SCROLL,wl_fixed_from_int((int)dx));
  zwlr_virtual_pointer_v1_frame(pointer);wl_display_roundtrip(display);return 0;
 }
 if(!strcmp(word,"kdown")||!strcmp(word,"kup")||!strcmp(word,"tap")) {
  uint32_t evdev;if(!*rest||strchr(rest,' ')||find_key(rest,&evdev)<0)return -1;
  if(!strcmp(word,"kup")){lift_key(evdev);return 0;}
  if(forbidden(evdev))return -2;
  if(!strcmp(word,"kdown"))return press_key(evdev);
  if(is_held(held_keys,key_count,evdev)>=0)return -1;
  key_event(evdev,1);usleep(15000);key_event(evdev,0);return 0;
 }
 if(!strcmp(word,"chord")){if(!*rest||strchr(rest,' '))return -1;return chord(rest);}
 if(!strcmp(word,"text")) {
  char *end;long size=strtol(rest,&end,10);if(*end||size<1||size>8192)return -1;
  unsigned char buffer[8193];if(read_exact(buffer,(size_t)size)<0)return -1;
  return type_text(buffer,(size_t)size);
 }
 return -1;
}

int session(struct wl_display *d,struct zwlr_virtual_pointer_manager_v1 *pointers,struct zwp_virtual_keyboard_manager_v1 *keyboards,struct wl_seat *seat,int argc,char **argv,volatile sig_atomic_t *stopped) {
 if(argc!=6)return 2;
 origin_x=atof(argv[2]);origin_y=atof(argv[3]);extent_w=atof(argv[4]);extent_h=atof(argv[5]);
 if(!isfinite(origin_x)||!isfinite(origin_y)||!(extent_w>=1&&extent_w<=65535)||!(extent_h>=1&&extent_h<=65535))return 2;
 if(!pointers||!keyboards||!seat)return 5;
 display=d;
 pointer=zwlr_virtual_pointer_manager_v1_create_virtual_pointer(pointers,NULL);
 keyboard=zwp_virtual_keyboard_manager_v1_create_virtual_keyboard(keyboards,seat);
 context=xkb_context_new(XKB_CONTEXT_NO_FLAGS);
 keymap=context?xkb_keymap_new_from_names(context,NULL,XKB_KEYMAP_COMPILE_NO_FLAGS):NULL;
 int error=0;
 if(!pointer||!keyboard||!keymap||upload(keymap)<0){error=8;goto done;}
 state=xkb_state_new(keymap);if(!state){error=8;goto done;}
 puts("READY");fflush(stdout);
 char line[256];
 if(read_line(line,sizeof(line),2000)<0||strcmp(line,"G")){error=9;goto done;}
 while(!*stopped) {
  int n=read_line(line,sizeof(line),2000);
  if(n==-2){if(key_count||button_count)release_all();continue;}
  if(n<0)break;
  int result=run(line);
  if(result==0)puts("OK");else if(result==-2)puts("ERR forbidden");else puts("ERR");
  fflush(stdout);
 }
done:
 if(keyboard&&state)release_all();
 if(pointer)zwlr_virtual_pointer_v1_destroy(pointer);
 if(keyboard)zwp_virtual_keyboard_v1_destroy(keyboard);
 if(display)wl_display_roundtrip(display);
 if(state)xkb_state_unref(state);
 if(keymap)xkb_keymap_unref(keymap);
 if(context)xkb_context_unref(context);
 return *stopped&&!error?10:error;
}
