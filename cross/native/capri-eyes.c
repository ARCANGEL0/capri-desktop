#define _GNU_SOURCE
/* Her fast eyes: one ext-image-copy-capture session per output, kept for the whole
 * job, so a frame is a buffer copy instead of a new grim process. Read-only: no
 * input, no files. stdin lines:
 *   outputs                      -> OUTPUT <name> <width> <height> ... END
 *   frame <name> <maxdim> [x y w h]  -> FRAME <w> <h> then w*h*4 BGRA bytes, or ERR
 * Coordinates are buffer pixels of that output. stdin closing ends it. */
#include <wayland-client.h>
#include <sys/mman.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <stdio.h>
#include <unistd.h>
#include <signal.h>
#include <poll.h>
#include "image-capture-source.h"
#include "image-copy-capture.h"

#define OUTPUTS_MAX 8

struct output {
 struct wl_output *wl;
 char name[64];
 int mode_w, mode_h;
 struct ext_image_copy_capture_session_v1 *session;
 uint32_t width, height, format;
 int formats_ok, session_done, stopped;
 struct wl_buffer *buffer;
 void *pixels;
 size_t size;
};

static struct wl_display *display;
static struct wl_shm *shm;
static struct ext_output_image_capture_source_manager_v1 *sources;
static struct ext_image_copy_capture_manager_v1 *copier;
static struct output outputs[OUTPUTS_MAX];
static int output_count;
static int frame_state;

static void out_geometry(void *d,struct wl_output *o,int32_t x,int32_t y,int32_t pw,int32_t ph,int32_t sub,const char *make,const char *model,int32_t t){(void)d;(void)o;(void)x;(void)y;(void)pw;(void)ph;(void)sub;(void)make;(void)model;(void)t;}
static void out_mode(void *d,struct wl_output *o,uint32_t flags,int32_t w,int32_t h,int32_t refresh){(void)o;(void)refresh;struct output *out=d;if(flags&WL_OUTPUT_MODE_CURRENT){out->mode_w=w;out->mode_h=h;}}
static void out_done(void *d,struct wl_output *o){(void)d;(void)o;}
static void out_scale(void *d,struct wl_output *o,int32_t f){(void)d;(void)o;(void)f;}
static void out_name(void *d,struct wl_output *o,const char *name){(void)o;struct output *out=d;snprintf(out->name,sizeof(out->name),"%s",name);}
static void out_description(void *d,struct wl_output *o,const char *text){(void)d;(void)o;(void)text;}
static const struct wl_output_listener output_listener={out_geometry,out_mode,out_done,out_scale,out_name,out_description};

static void global(void *data,struct wl_registry *r,uint32_t id,const char *name,uint32_t version) {
 (void)data;
 if(!strcmp(name,"wl_shm"))shm=wl_registry_bind(r,id,&wl_shm_interface,1);
 else if(!strcmp(name,"ext_output_image_capture_source_manager_v1"))sources=wl_registry_bind(r,id,&ext_output_image_capture_source_manager_v1_interface,1);
 else if(!strcmp(name,"ext_image_copy_capture_manager_v1"))copier=wl_registry_bind(r,id,&ext_image_copy_capture_manager_v1_interface,1);
 else if(!strcmp(name,"wl_output")&&output_count<OUTPUTS_MAX&&version>=4) {
  struct output *out=&outputs[output_count++];
  out->wl=wl_registry_bind(r,id,&wl_output_interface,4);
  wl_output_add_listener(out->wl,&output_listener,out);
 }
}
static void gone(void *data,struct wl_registry *r,uint32_t id){(void)data;(void)r;(void)id;}

static int usable(uint32_t format){return format==WL_SHM_FORMAT_XRGB8888||format==WL_SHM_FORMAT_ARGB8888||format==WL_SHM_FORMAT_XBGR8888||format==WL_SHM_FORMAT_ABGR8888;}

static void s_size(void *d,struct ext_image_copy_capture_session_v1 *s,uint32_t w,uint32_t h){(void)s;struct output *out=d;out->width=w;out->height=h;}
static void s_shm(void *d,struct ext_image_copy_capture_session_v1 *s,uint32_t format){(void)s;struct output *out=d;if(usable(format)&&(!out->formats_ok||format==WL_SHM_FORMAT_XRGB8888)){out->format=format;out->formats_ok=1;}}
static void s_device(void *d,struct ext_image_copy_capture_session_v1 *s,struct wl_array *a){(void)d;(void)s;(void)a;}
static void s_dmabuf(void *d,struct ext_image_copy_capture_session_v1 *s,uint32_t f,struct wl_array *m){(void)d;(void)s;(void)f;(void)m;}
static void s_done(void *d,struct ext_image_copy_capture_session_v1 *s){(void)s;struct output *out=d;out->session_done=1;}
static void s_stopped(void *d,struct ext_image_copy_capture_session_v1 *s){(void)s;struct output *out=d;out->stopped=1;}
static const struct ext_image_copy_capture_session_v1_listener session_listener={s_size,s_shm,s_device,s_dmabuf,s_done,s_stopped};

static void f_transform(void *d,struct ext_image_copy_capture_frame_v1 *f,uint32_t t){(void)d;(void)f;(void)t;}
static void f_damage(void *d,struct ext_image_copy_capture_frame_v1 *f,int32_t x,int32_t y,int32_t w,int32_t h){(void)d;(void)f;(void)x;(void)y;(void)w;(void)h;}
static void f_time(void *d,struct ext_image_copy_capture_frame_v1 *f,uint32_t a,uint32_t b,uint32_t c){(void)d;(void)f;(void)a;(void)b;(void)c;}
static void f_ready(void *d,struct ext_image_copy_capture_frame_v1 *f){(void)d;(void)f;frame_state=1;}
static void f_failed(void *d,struct ext_image_copy_capture_frame_v1 *f,uint32_t reason){(void)d;(void)f;(void)reason;frame_state=-1;}
static const struct ext_image_copy_capture_frame_v1_listener frame_listener={f_transform,f_damage,f_time,f_ready,f_failed};

static void drop_buffer(struct output *out) {
 if(out->buffer){wl_buffer_destroy(out->buffer);out->buffer=NULL;}
 if(out->pixels){munmap(out->pixels,out->size);out->pixels=NULL;}
}

static int prepare(struct output *out) {
 if(out->session&&out->stopped){ext_image_copy_capture_session_v1_destroy(out->session);out->session=NULL;drop_buffer(out);}
 if(!out->session) {
  struct ext_image_capture_source_v1 *source=ext_output_image_capture_source_manager_v1_create_source(sources,out->wl);
  out->session_done=out->formats_ok=out->stopped=0;
  out->session=ext_image_copy_capture_manager_v1_create_session(copier,source,0);
  ext_image_copy_capture_session_v1_add_listener(out->session,&session_listener,out);
  for(int i=0;i<50&&!out->session_done&&!out->stopped;i++)if(wl_display_roundtrip(display)<0)return -1;
  ext_image_capture_source_v1_destroy(source);
  if(!out->session_done||!out->formats_ok||!out->width||!out->height)return -1;
 }
 size_t size=(size_t)out->width*out->height*4;
 if(!out->buffer||out->size!=size) {
  drop_buffer(out);
  int fd=memfd_create("capri-eyes",MFD_CLOEXEC);if(fd<0)return -1;
  if(ftruncate(fd,(off_t)size)<0){close(fd);return -1;}
  out->pixels=mmap(NULL,size,PROT_READ|PROT_WRITE,MAP_SHARED,fd,0);
  if(out->pixels==MAP_FAILED){out->pixels=NULL;close(fd);return -1;}
  struct wl_shm_pool *pool=wl_shm_create_pool(shm,fd,(int32_t)size);
  out->buffer=wl_shm_pool_create_buffer(pool,0,(int32_t)out->width,(int32_t)out->height,(int32_t)(out->width*4),out->format);
  wl_shm_pool_destroy(pool);close(fd);out->size=size;
 }
 return 0;
}

static int capture(struct output *out) {
 if(prepare(out)<0)return -1;
 struct ext_image_copy_capture_frame_v1 *frame=ext_image_copy_capture_session_v1_create_frame(out->session);
 ext_image_copy_capture_frame_v1_add_listener(frame,&frame_listener,out);
 ext_image_copy_capture_frame_v1_attach_buffer(frame,out->buffer);
 ext_image_copy_capture_frame_v1_damage_buffer(frame,0,0,(int32_t)out->width,(int32_t)out->height);
 frame_state=0;ext_image_copy_capture_frame_v1_capture(frame);
 for(int i=0;i<200&&frame_state==0;i++)if(wl_display_dispatch(display)<0)break;
 ext_image_copy_capture_frame_v1_destroy(frame);
 return frame_state==1?0:-1;
}

static int write_all(const void *data,size_t size) {
 const unsigned char *at=data;
 while(size){ssize_t n=write(STDOUT_FILENO,at,size);if(n<=0)return -1;at+=n;size-=(size_t)n;}
 return 0;
}

static int send_frame(struct output *out,int maxdim,int cx,int cy,int cw,int ch) {
 if(cw<=0||ch<=0){cx=0;cy=0;cw=(int)out->width;ch=(int)out->height;}
 if(cx<0||cy<0||cx+cw>(int)out->width||cy+ch>(int)out->height)return -1;
 int dw=cw,dh=ch;
 if(maxdim>0&&(cw>maxdim||ch>maxdim)){if(cw>=ch){dw=maxdim;dh=(int)((long)ch*maxdim/cw);}else{dh=maxdim;dw=(int)((long)cw*maxdim/ch);}}
 if(dw<1)dw=1;
 if(dh<1)dh=1;
 unsigned char *rows=malloc((size_t)dw*dh*4);if(!rows)return -1;
 const unsigned char *src=out->pixels;int stride=(int)out->width*4;
 int swap=out->format==WL_SHM_FORMAT_XBGR8888||out->format==WL_SHM_FORMAT_ABGR8888;
 for(int y=0;y<dh;y++) {
  int y0=cy+(int)((long)y*ch/dh),y1=cy+(int)((long)(y+1)*ch/dh);if(y1<=y0)y1=y0+1;
  for(int x=0;x<dw;x++) {
   int x0=cx+(int)((long)x*cw/dw),x1=cx+(int)((long)(x+1)*cw/dw);if(x1<=x0)x1=x0+1;
   unsigned long b=0,g=0,r=0,n=0;
   for(int yy=y0;yy<y1;yy++){const unsigned char *p=src+(size_t)yy*stride+(size_t)x0*4;for(int xx=x0;xx<x1;xx++,p+=4){b+=p[0];g+=p[1];r+=p[2];n++;}}
   unsigned char *o=rows+((size_t)y*dw+x)*4;
   o[0]=(unsigned char)((swap?r:b)/n);o[1]=(unsigned char)(g/n);o[2]=(unsigned char)((swap?b:r)/n);o[3]=255;
  }
 }
 char head[64];int len=snprintf(head,sizeof(head),"FRAME %d %d\n",dw,dh);
 int result=write_all(head,(size_t)len)<0||write_all(rows,(size_t)dw*dh*4)<0?-2:0;
 free(rows);return result;
}

static struct output *find(const char *name){for(int i=0;i<output_count;i++)if(!strcmp(outputs[i].name,name))return &outputs[i];return NULL;}

int main(int argc,char **argv) {
 signal(SIGPIPE,SIG_IGN);
 display=wl_display_connect(NULL);if(!display)return 3;
 struct wl_registry *r=wl_display_get_registry(display);const struct wl_registry_listener listener={global,gone};
 wl_registry_add_listener(r,&listener,NULL);
 if(wl_display_roundtrip(display)<0||wl_display_roundtrip(display)<0)return 4;
 if(argc>1&&!strcmp(argv[1],"--probe")){printf("{\"image_copy_capture\":%s,\"outputs\":%d}\n",sources&&copier&&shm?"true":"false",output_count);return 0;}
 if(!sources||!copier||!shm||!output_count)return 5;
 puts("READY");fflush(stdout);
 char line[256];
 while(fgets(line,sizeof(line),stdin)) {
  line[strcspn(line,"\n")]=0;
  if(!strcmp(line,"outputs")) {
   for(int i=0;i<output_count;i++)printf("OUTPUT %s %d %d\n",outputs[i].name,outputs[i].mode_w,outputs[i].mode_h);
   puts("END");fflush(stdout);continue;
  }
  char name[64];int maxdim=0,x=0,y=0,w=0,h=0;
  int n=sscanf(line,"frame %63s %d %d %d %d %d",name,&maxdim,&x,&y,&w,&h);
  struct output *out=(n==2||n==6)?find(name):NULL;
  if(!out||maxdim<0||maxdim>8192){puts("ERR");fflush(stdout);continue;}
  if(capture(out)<0){puts("ERR capture");fflush(stdout);continue;}
  int sent=send_frame(out,maxdim,x,y,w,h);
  if(sent==-2)break;
  if(sent<0){puts("ERR region");}
  fflush(stdout);
 }
 for(int i=0;i<output_count;i++){drop_buffer(&outputs[i]);if(outputs[i].session)ext_image_copy_capture_session_v1_destroy(outputs[i].session);}
 wl_display_disconnect(display);
 return 0;
}
