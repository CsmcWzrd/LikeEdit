#define _POSIX_C_SOURCE 200809L
#include "compat_conio.h"
#include "platform.h"
#include <errno.h>
#include <locale.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/ioctl.h>
#include <sys/select.h>
#include <termios.h>
#include <time.h>
#include <unistd.h>

/* Dependency-free POSIX terminal backend. API matches the bundled LikeConio
   subset; the original ncurses implementation remains compat_ncurses.c. */
static struct termios saved_termios;
static struct sigaction saved_winch,saved_hup,saved_term,saved_int;
static volatile sig_atomic_t resized;
static int started,fg=7,bg=0,applied_fg=-1,applied_bg=-1,screen_w=80,screen_h=24;
static int output_failed;
static char output[32768];
static size_t output_used;
static unsigned char pending[64];
static size_t pending_count;
static ConioMouseEvent mouse_event;
static int last_mouse_x,last_mouse_y,last_mouse_button;
static uint64_t last_mouse_ms;
static const char finish_sequence[]="\033[?1000l\033[?1006l\033[0m\033[?25h\033[?7h\033[?1049l";

static int flush_output(void) {
    size_t n=0;
    while(n<output_used) {
        ssize_t k=write(STDOUT_FILENO,output+n,output_used-n);
        if(k<0&&errno==EINTR)continue;
        if(k<=0){output_failed=1;output_used=0;return -1;}
        n+=(size_t)k;
    }
    output_used=0;return 0;
}
static void emit(const char *s,size_t n) {
    if(output_failed)return;
    while(n) {
        size_t room=sizeof(output)-output_used, take=n<room?n:room;
        memcpy(output+output_used,s,take);output_used+=take;s+=take;n-=take;
        if(output_used==sizeof(output)&&flush_output())return;
    }
}
static void literal(const char *s){emit(s,strlen(s));}
static void dimensions(void) {
    struct winsize size;
    if(ioctl(STDOUT_FILENO,TIOCGWINSZ,&size)==0) {
        if(size.ws_col)screen_w=size.ws_col;
        if(size.ws_row)screen_h=size.ws_row;
    }
}
static void on_resize(int sig){(void)sig;resized=1;}
static void on_terminate(int sig) {
    if(started) {
        (void)tcsetattr(STDIN_FILENO,TCSANOW,&saved_termios);
        (void)write(STDOUT_FILENO,finish_sequence,sizeof(finish_sequence)-1);
    }
    _exit(128+sig);
}
int conio_init(void) {
    struct termios raw;struct sigaction action;
    const char *term;
    if(started)return CONIO_OK;
    if(!le_is_terminal())return CONIO_ERROR;
    term=getenv("TERM");
    if(term&&(!strcmp(term,"dumb")||!*term))return CONIO_ERROR;
    if(tcgetattr(STDIN_FILENO,&saved_termios))return CONIO_ERROR;
    raw=saved_termios;
    raw.c_iflag&=(tcflag_t)~(BRKINT|ICRNL|INPCK|ISTRIP|IXON|IXOFF);
    raw.c_lflag&=(tcflag_t)~(ECHO|ICANON|IEXTEN|ISIG);
    raw.c_cflag|=CS8;
    raw.c_cc[VMIN]=1;raw.c_cc[VTIME]=0;
    if(tcsetattr(STDIN_FILENO,TCSAFLUSH,&raw))return CONIO_ERROR;
    started=1;output_used=0;pending_count=0;output_failed=0;resized=0;
    memset(&mouse_event,0,sizeof(mouse_event));last_mouse_ms=0;
    applied_fg=applied_bg=-1;
    memset(&action,0,sizeof(action));sigemptyset(&action.sa_mask);
    action.sa_handler=on_resize;sigaction(SIGWINCH,&action,&saved_winch);
    action.sa_handler=on_terminate;sigaction(SIGHUP,&action,&saved_hup);sigaction(SIGTERM,&action,&saved_term);sigaction(SIGINT,&action,&saved_int);
    setlocale(LC_CTYPE,"");dimensions();
    literal("\033[?1049h\033[?7l\033[?25l\033[0m\033[?1000h\033[?1006h");
    return CONIO_OK;
}
void conio_end(void) {
    if(!started)return;
    literal(finish_sequence);flush_output();
    (void)tcsetattr(STDIN_FILENO,TCSANOW,&saved_termios);
    sigaction(SIGWINCH,&saved_winch,NULL);sigaction(SIGHUP,&saved_hup,NULL);sigaction(SIGTERM,&saved_term,NULL);sigaction(SIGINT,&saved_int,NULL);
    started=0;
}
int conio_refresh(void){return flush_output();}
int conio_clrscr(void){literal("\033[0m\033[H\033[2J");applied_fg=applied_bg=-1;return 0;}
int conio_gotoxy(int x,int y) {
    char s[48];int n;
    if(x<1||y<1||x>screen_w||y>screen_h)return -1;
    n=snprintf(s,sizeof(s),"\033[%d;%dH",y,x);emit(s,(size_t)n);return 0;
}
int conio_screenwidth(void){return screen_w;}
int conio_screenheight(void){return screen_h;}
int conio_textcolor(int color){fg=color&15;return 0;}
int conio_textbackground(int color){bg=color&15;return 0;}
int conio_setcursor(int cursor){literal(cursor==CONIO_CURSOR_HIDDEN?"\033[?25l":"\033[?25h");return 0;}
int conio_putcp(uint32_t cp) {
    static const int ansi[8]={0,4,2,6,1,5,3,7};
    char seq[48],s[4];size_t n;
    if(cp>0x10ffff||(cp>=0xd800&&cp<=0xdfff)||cp<32||(cp>=0x7f&&cp<0xa0))cp='?';
    if(applied_fg!=fg||applied_bg!=bg) {
        int k=snprintf(seq,sizeof(seq),"\033[%d;%dm",(fg>7?90:30)+ansi[fg&7],(bg>7?100:40)+ansi[bg&7]);
        emit(seq,(size_t)k);applied_fg=fg;applied_bg=bg;
    }
    if(cp<0x80){s[0]=(char)cp;n=1;}
    else if(cp<0x800){s[0]=(char)(0xc0|(cp>>6));s[1]=(char)(0x80|(cp&63));n=2;}
    else if(cp<0x10000){s[0]=(char)(0xe0|(cp>>12));s[1]=(char)(0x80|((cp>>6)&63));s[2]=(char)(0x80|(cp&63));n=3;}
    else{s[0]=(char)(0xf0|(cp>>18));s[1]=(char)(0x80|((cp>>12)&63));s[2]=(char)(0x80|((cp>>6)&63));s[3]=(char)(0x80|(cp&63));n=4;}
    emit(s,n);return output_failed?-1:0;
}
int conio_putwch(wchar_t value){return conio_putcp((uint32_t)value);}
static int read_byte(int timeout_ms) {
    unsigned char c;ssize_t n;
    if(pending_count){c=pending[0];memmove(pending,pending+1,--pending_count);return c;}
    if(timeout_ms>=0) {
        fd_set readset;struct timeval timeout;
        FD_ZERO(&readset);FD_SET(STDIN_FILENO,&readset);
        timeout.tv_sec=timeout_ms/1000;timeout.tv_usec=(timeout_ms%1000)*1000;
        int ready=select(STDIN_FILENO+1,&readset,NULL,NULL,&timeout);
        if(ready<=0)return -1;
    }
    n=read(STDIN_FILENO,&c,1);
    return n==1?(int)c:-1;
}
static void push_back(const unsigned char *bytes,size_t n) {
    if(n>sizeof(pending)-pending_count)n=sizeof(pending)-pending_count;
    memmove(pending+n,pending,pending_count);memcpy(pending,bytes,n);pending_count+=n;
}
int conio_getmouse(ConioMouseEvent *event) {
    if(!event)return -1;
    *event=mouse_event;return 0;
}
static int decode_mouse(const unsigned char *s,size_t n) {
    /* SGR mouse: [<button;x;yM or m. Parse bounded integers, never scanf
       overflowing input supplied by a terminal or a redirected PTY. */
    if(n<8||s[0]!='['||s[1]!='<'||(s[n-1]!='M'&&s[n-1]!='m'))return CONIO_KEY_UNKNOWN;
    unsigned values[3]={0,0,0};size_t p=2;
    for(int field=0;field<3;field++) {
        int digits=0;
        while(p<n-1&&s[p]>='0'&&s[p]<='9') {
            if(values[field]>3276u||(values[field]==3276u&&s[p]>'7'))return CONIO_KEY_UNKNOWN;
            values[field]=values[field]*10u+(unsigned)(s[p]-'0');p++;digits++;
        }
        if(!digits)return CONIO_KEY_UNKNOWN;
        if(field<2&&(p>=n-1||s[p++]!=';'))return CONIO_KEY_UNKNOWN;
    }
    if(p!=n-1||values[0]>255u||!values[1]||!values[2])return CONIO_KEY_UNKNOWN;
    unsigned b=values[0];
    if(b&32u)return CONIO_KEY_UNKNOWN; /* No drag tracking is requested. */
    mouse_event.x=(int)values[1];mouse_event.y=(int)values[2];
    mouse_event.released=s[n-1]=='m';mouse_event.clicks=1;
    mouse_event.button=(b&64u)?((b&1u)?5:4):(int)(b&3u)+1;
    if(mouse_event.button==4&&!(b&64u))mouse_event.released=1;
    if(!mouse_event.released&&!(b&64u)) {
        struct timespec ts;uint64_t now=0;
        if(clock_gettime(CLOCK_MONOTONIC,&ts)==0)now=(uint64_t)ts.tv_sec*1000u+(uint64_t)ts.tv_nsec/1000000u;
        if(now&&last_mouse_ms&&now>=last_mouse_ms&&now-last_mouse_ms<=500u&&
           mouse_event.x==last_mouse_x&&mouse_event.y==last_mouse_y&&mouse_event.button==last_mouse_button) {
            mouse_event.clicks=2;last_mouse_ms=0;
        } else {
            last_mouse_ms=now;last_mouse_x=mouse_event.x;last_mouse_y=mouse_event.y;last_mouse_button=mouse_event.button;
        }
    }
    return CONIO_KEY_MOUSE;
}
static int escape_key(void) {
    unsigned char seq[32];size_t n=0;int c=read_byte(40);
    if(c<0)return 27;
    seq[n++]=(unsigned char)c;
    if(c!='['&&c!='O'){push_back(seq,n);return 27;}
    int intro=c;
    while(n<sizeof(seq)-1) {
        c=read_byte(40);if(c<0){push_back(seq,n);return 27;}
        seq[n++]=(unsigned char)c;
        if(c>=0x40&&c<=0x7e)break;
    }
    seq[n]=0;
    if(intro=='['&&n>1&&seq[1]=='<')return decode_mouse(seq,n);
    if(c=='A')return CONIO_KEY_UP;
    if(c=='B')return CONIO_KEY_DOWN;
    if(c=='C')return CONIO_KEY_RIGHT;
    if(c=='D')return CONIO_KEY_LEFT;
    if(c=='H')return CONIO_KEY_HOME;
    if(c=='F')return CONIO_KEY_END;
    if(c=='Z')return CONIO_KEY_BACKTAB;
    if(intro=='O'&&c>='P'&&c<='S')return CONIO_KEY_F1+(c-'P');
    if(c=='~') {
        int value=0;
        for(size_t i=1;i+1<n&&seq[i]>='0'&&seq[i]<='9';i++)value=value*10+seq[i]-'0';
        switch(value) {
            case 1:case 7:return CONIO_KEY_HOME;
            case 2:return CONIO_KEY_INSERT;
            case 3:return CONIO_KEY_DELETE;
            case 4:case 8:return CONIO_KEY_END;
            case 5:return CONIO_KEY_PAGEUP;
            case 6:return CONIO_KEY_PAGEDOWN;
            case 11:return CONIO_KEY_F1;case 12:return CONIO_KEY_F2;
            case 13:return CONIO_KEY_F3;case 14:return CONIO_KEY_F4;
            case 15:return CONIO_KEY_F5;case 17:return CONIO_KEY_F6;
            case 18:return CONIO_KEY_F7;case 19:return CONIO_KEY_F8;
            case 20:return CONIO_KEY_F9;case 21:return CONIO_KEY_F10;
            case 23:return CONIO_KEY_F11;case 24:return CONIO_KEY_F12;
            default:break;
        }
    }
    return CONIO_KEY_UNKNOWN;
}
int conio_getwch(void) {
    if(resized){resized=0;dimensions();return CONIO_KEY_RESIZE;}
    if(flush_output())return -1;
    int first=read_byte(-1);
    if(first<0){if(resized){resized=0;dimensions();return CONIO_KEY_RESIZE;}return -1;}
    if(first==27)return escape_key();
    if(first<0x80)return first;
    int extra;uint32_t cp,min;
    if(first>=0xc2&&first<=0xdf){extra=1;cp=(uint32_t)first&31;min=0x80;}
    else if(first>=0xe0&&first<=0xef){extra=2;cp=(uint32_t)first&15;min=0x800;}
    else if(first>=0xf0&&first<=0xf4){extra=3;cp=(uint32_t)first&7;min=0x10000;}
    else return 0xfffd;
    for(int i=0;i<extra;i++) {
        int b=read_byte(100);
        if(b<0)return 0xfffd;
        if((b&0xc0)!=0x80){unsigned char q=(unsigned char)b;push_back(&q,1);return 0xfffd;}
        cp=(cp<<6)|((uint32_t)b&63);
    }
    if(cp<min||cp>0x10ffff||(cp>=0xd800&&cp<=0xdfff))return 0xfffd;
    return (int)cp;
}
