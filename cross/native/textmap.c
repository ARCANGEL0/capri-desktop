#define _GNU_SOURCE
/* A throwaway keymap with one keycode per distinct character, so any text types the
 * same whatever layout the desktop uses. */
#include <stdio.h>
#include <stdlib.h>
#include "session.h"

static uint32_t utf8(const unsigned char *s,size_t n,size_t *used) {
 uint32_t v;if(!n)return 0;
 if(s[0]<128){*used=1;return s[0];}
 int bytes;
 if((s[0]&0xe0)==0xc0)bytes=2;
 else if((s[0]&0xf0)==0xe0)bytes=3;
 else if((s[0]&0xf8)==0xf0)bytes=4;
 else return 0;
 if(n<(size_t)bytes)return 0;
 v=s[0]&((1u<<(7-bytes))-1);
 for(int i=1;i<bytes;i++){if((s[i]&0xc0)!=0x80)return 0;v=(v<<6)|(s[i]&0x3f);}
 if(v>0x10ffff||(v>=0xd800&&v<=0xdfff)||(bytes==2&&v<128)||(bytes==3&&v<2048)||(bytes==4&&v<65536))return 0;
 *used=(size_t)bytes;return v;
}

int text_keymap(const unsigned char *bytes,size_t size,uint32_t codes[512],size_t *length,uint32_t unique[240],size_t *unique_count) {
 *length=0;*unique_count=0;
 for(size_t offset=0;offset<size;){
  size_t used=0;uint32_t cp=utf8(bytes+offset,size-offset,&used);if(!cp||*length>=512)return -1;offset+=used;
  size_t i;for(i=0;i<*unique_count&&unique[i]!=cp;i++);
  if(i==*unique_count){if(*unique_count>=240)return -1;unique[(*unique_count)++]=cp;}
  codes[(*length)++]=(uint32_t)i;
 }
 return 0;
}

char *keymap_source(const uint32_t *unique,size_t unique_count) {
 size_t size=48000;char *keymap=malloc(size);if(!keymap)return NULL;size_t at=0;
 at+=(size_t)snprintf(keymap+at,size-at,"xkb_keymap { xkb_keycodes \"capri\" { minimum=8; maximum=255;");
 for(size_t i=0;i<unique_count;i++)at+=(size_t)snprintf(keymap+at,size-at,"<K%03zu>=%zu;",i,i+8);
 at+=(size_t)snprintf(keymap+at,size-at,"}; xkb_types \"capri\" { type \"ONE_LEVEL\" { modifiers=None; level_name[Level1]=\"Any\"; }; }; xkb_compatibility \"capri\" {}; xkb_symbols \"capri\" {");
 for(size_t i=0;i<unique_count;i++)at+=(size_t)snprintf(keymap+at,size-at,"key <K%03zu> { type=\"ONE_LEVEL\", [ U%08X ] };",i,unique[i]);
 snprintf(keymap+at,size-at,"}; };");
 return keymap;
}
