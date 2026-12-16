#define _POSIX_C_SOURCE 200809L
#include "diff_ui.h"
#include "diff_dir.h"
#include "editor.h"
#include "platform.h"
#include "history.h"
#ifdef LIKEEDIT_SYSTEM_CONIO
#include <conio.h>
#else
#include "compat_conio.h"
#endif
#include <errno.h>
#include <limits.h>
#include <stdint.h>
#include <signal.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>
#ifdef _WIN32
#include <fcntl.h>
#include <io.h>
#endif

typedef struct {
    LE_DiffText left, right;
    LE_Diff diff;
} Comparison;
typedef struct {
    LE_DiffOptions compare;
    size_t context;
    int plain, brief, interactive;
    const char *left, *right;
} Options;

static void comparison_free(Comparison *c) {
    le_diff_free(&c->diff);
    le_diff_text_free(&c->left);
    le_diff_text_free(&c->right);
    memset(c,0,sizeof(*c));
}
static int text_load(const char *path, LE_DiffText *text, char *error, size_t cap) {
    unsigned char *raw=NULL; size_t length=0;
    if(path && le_read_file(path,&raw,&length,error,cap)) return -1;
    int result=le_diff_text_parse(text,raw?raw:(const unsigned char *)"",length,error,cap);
    free(raw);return result;
}
static int comparison_load(const char *left,const char *right,const Options *o,
                            Comparison *c,char *error,size_t cap) {
    memset(c,0,sizeof(*c));
    if(text_load(left,&c->left,error,cap)||text_load(right,&c->right,error,cap)||
       le_diff_build(&c->left,&c->right,&o->compare,&c->diff,error,cap)) {
        comparison_free(c);return -1;
    }
    return 0;
}
/* Path labels are escaped in reports; raw source text in unified patches stays
   byte-exact. The full-screen viewer never outputs terminal control characters. */
static void report_label(FILE *out,const char *s) {
    for(const unsigned char *p=(const unsigned char *)(s?s:"/dev/null");*p;p++) {
        if(*p=='\n') fputs("\\n",out);
        else if(*p=='\r') fputs("\\r",out);
        else if(*p=='\t') fputs("\\t",out);
        else if(*p<32||*p==127) fprintf(out,"\\x%02x",*p);
        else fputc(*p,out);
    }
}
static void remember_comparison(const Comparison *c,const char *left,const char *right) {
    const char *paths[2]={left,right};
    int text[2]={!c->left.binary,!c->right.binary};
    for(int i=0;i<2;i++)if(paths[i]&&text[i]) {
        char error[256]={0};
        if(le_history_record(NULL,paths[i],error,sizeof(error))) {
            fputs("LikeEdit: comparison succeeded, but history could not be saved: ",stderr);
            report_label(stderr,error);fputc('\n',stderr);break;
        }
    }
}
void le_diff_usage(const char *exe) {
    printf("Diff: %s -d [options] FILE1 FILE2\n",exe);
    printf("      %s -d [options] DIR1 DIR2\n",exe);
    puts("  Interactive terminals show aligned panes or a recursive directory list.\n"
         "  Redirected output produces unified diffs. Diff viewing is read-only.\n"
         "  -u, --unified        print unified output, even on a terminal\n"
         "  --context N          unified context lines (0..10000; default 3)\n"
         "  --brief              print comparison statuses\n"
         "  --interactive        require the full-screen viewer\n"
         "  --ignore-eol          ignore CRLF versus LF; final newline still counts\n"
         "  -w, --ignore-space   ignore ASCII spaces and tabs\n"
         "  -i, --ignore-case    ignore ASCII letter case\n"
         "  --                   end options (for paths starting with '-')\n"
         "  Keys: arrows/hjkl, PgUp/PgDn, g/G, n/p next/previous change,\n"
         "        Tab active pane, r refresh, ? help, q/Esc quit or return.\n"
         "  Directory: Enter opens selected file pair; f toggles differences only.\n"
         "  Exit codes: 0 equal, 1 different, 2 error.");
}
static int number(const char *s,size_t *result) {
    if(!*s) return 0;
    size_t n=0;
    for(;*s;s++) {if(*s<'0'||*s>'9') return 0;n=n*10+(size_t)(*s-'0');if(n>10000) return 0;}
    *result=n;return 1;
}
static int parse(int argc,char **argv,Options *o) {
    memset(o,0,sizeof(*o));o->context=3;
    int ended=0,paths=0;
    for(int i=0;i<argc;i++) {
        const char *arg=argv[i];
        if(!ended&&!strcmp(arg,"--")) {ended=1;continue;}
        if(!ended&&(!strcmp(arg,"-h")||!strcmp(arg,"--help"))) {le_diff_usage("likeedit");return 1;}
        if(!ended&&(!strcmp(arg,"-u")||!strcmp(arg,"--unified"))) {o->plain=1;continue;}
        if(!ended&&!strcmp(arg,"--brief")) {o->brief=1;o->plain=1;continue;}
        if(!ended&&!strcmp(arg,"--interactive")) {o->interactive=1;continue;}
        if(!ended&&!strcmp(arg,"--ignore-eol")) {o->compare.ignore_eol=1;continue;}
        if(!ended&&(!strcmp(arg,"--ignore-space")||!strcmp(arg,"-w"))) {o->compare.ignore_space=1;continue;}
        if(!ended&&(!strcmp(arg,"--ignore-case")||!strcmp(arg,"-i"))) {o->compare.ignore_case=1;continue;}
        if(!ended&&!strcmp(arg,"--context")) {
            if(++i>=argc||!number(argv[i],&o->context)) {fputs("LikeEdit: --context needs an integer 0..10000\n",stderr);return -1;}
            continue;
        }
        if(!ended&&!strncmp(arg,"--unified=",10)) {
            if(!number(arg+10,&o->context)) {fputs("LikeEdit: --unified needs an integer 0..10000\n",stderr);return -1;}
            o->plain=1;continue;
        }
        if(!ended&&arg[0]=='-'&&arg[1]) {fputs("LikeEdit: unknown diff option: ",stderr);report_label(stderr,arg);fputc('\n',stderr);return -1;}
        if(paths==0) o->left=arg;
        else if(paths==1) o->right=arg;
        else {fputs("LikeEdit: -d requires exactly two paths\n",stderr);return -1;}
        paths++;
    }
    if(paths!=2) {fputs("LikeEdit: -d requires exactly two files or two directories; see --help\n",stderr);return -1;}
    if(o->plain&&o->interactive) {fputs("LikeEdit: --interactive cannot be combined with --unified or --brief\n",stderr);return -1;}
    return 0;
}
static void put_cp(uint32_t cp) {
#ifdef LIKEEDIT_SYSTEM_CONIO
    conio_putwch((wchar_t)cp);
#else
    conio_putcp(cp);
#endif
}
static void at(int x,int y,uint32_t cp,int fg,int bg) {
    if(x<1||y<1||x>conio_screenwidth()||y>conio_screenheight()) return;
#ifdef LIKEEDIT_SYSTEM_CONIO
    /* Original Conio enables scrolling; keep the lower-right cell unused. */
    if(y==conio_screenheight()) {
        int columns=le_display_width(cp);
        if(columns<1) columns=1;
        if(x+columns-1>=conio_screenwidth()) return;
    }
#endif
    conio_textcolor(fg);conio_textbackground(bg);conio_gotoxy(x,y);
    put_cp(cp);
}
static void fill(int x,int y,int width,int fg,int bg) {
    if(width<=0||y<1||y>conio_screenheight()) return;
    if(x<1) {width-=1-x;x=1;}
    if(x+width-1>conio_screenwidth()) width=conio_screenwidth()-x+1;
#ifdef LIKEEDIT_SYSTEM_CONIO
    if(y==conio_screenheight()&&x+width-1==conio_screenwidth()) width--;
#endif
    if(width<=0) return;
    conio_textcolor(fg);conio_textbackground(bg);conio_gotoxy(x,y);
    for(int i=0;i<width;i++) put_cp(' ');
}
/* Render a UTF-8 slice clipped to terminal columns. Tabs are expanded and all
   C0/C1 controls become '?' to keep file contents from controlling the TTY. */
static int text_at(int x,int y,const char *s,size_t len,int width,size_t offset,int fg,int bg) {
    if(width<=0) return 0;
    size_t byte=0,col=0;int visible_base=0;
    while(byte<len) {
        uint32_t cp;size_t used;
        if(!le_utf8_decode(s+byte,len-byte,&cp,&used)) {cp='?';used=1;}
        byte+=used;
        if(cp==0xfeff) continue;
        if(cp=='\t') {
            if(col>=offset+(size_t)width)break;
            size_t n=4-col%4;
            for(size_t j=0;j<n;j++,col++) {
                visible_base=col>=offset&&col-offset<(size_t)width;
                if(visible_base) at(x+(int)(col-offset),y,' ',fg,bg);
            }
            continue;
        }
        if(cp<32||(cp>=127&&cp<160)) cp='?';
        int cw=le_display_width(cp);
        if(cw<0) cw=1;
        /* Combining marks are emitted with the preceding visible base; avoid
           positioning them over a line-number column after a horizontal clip. */
        if(cw==0) {
            if(visible_base&&col>offset&&col-offset<=(size_t)width) put_cp(cp);
            continue;
        }
        if(col>=offset+(size_t)width)break;
        visible_base=col>=offset&&col-offset+(size_t)cw<=(size_t)width;
        if(visible_base)at(x+(int)(col-offset),y,cp,fg,bg);
        col+=(size_t)cw;
    }
    return col>offset?(int)((col-offset)<(size_t)width?(col-offset):(size_t)width):0;
}
static void label(int x,int y,const char *s,int width,int fg,int bg) {
    text_at(x,y,s,strlen(s),width,0,fg,bg);
}
static void banner(int y,const char *s,int bg) {
    fill(1,y,conio_screenwidth(),CONIO_WHITE,bg);
    label(2,y,s,conio_screenwidth()-2,CONIO_WHITE,bg);
}
static const char *eol_name(LE_DiffEol eol) {return eol==LE_EOL_CRLF?"[CRLF]":eol==LE_EOL_LF?"[LF]":"[no LF]";}
static size_t selected_hunk(const LE_Diff *d,size_t row) {
    size_t n=0;for(size_t i=0;i<d->hunk_count;i++) {if(d->hunks[i]>row)break;n=i+1;}return n;
}
static size_t next_hunk(const LE_Diff *d,size_t row,int backwards) {
    if(!d->hunk_count) return row;
    if(backwards) {
        for(size_t i=d->hunk_count;i>0;i--) if(d->hunks[i-1]<row) return d->hunks[i-1];
        return d->hunks[d->hunk_count-1];
    }
    for(size_t i=0;i<d->hunk_count;i++) if(d->hunks[i]>row) return d->hunks[i];
    return d->hunks[0];
}
static void pane_line(const LE_DiffText *t,size_t index,const LE_DiffRow *row,int side,
                       int x,int y,int width,size_t horizontal,int selected) {
    int changed=row->kind!=LE_DIFF_EQUAL;
    int bg=changed?(side?CONIO_BLUE:CONIO_RED):CONIO_BLACK;
    int fg=changed?CONIO_WHITE:CONIO_LIGHTGRAY;
    fill(x,y,width,fg,bg);
    if(width<3) return;
    at(x,y,selected?'>':' ',CONIO_YELLOW,bg);
    if(index==LE_DIFF_NONE) {label(x+2,y,"~",width-2,CONIO_DARKGRAY,bg);return;}
    size_t n=t->count;int digits=1;while(n>=10){digits++;n/=10;}
    int gutter=digits+3;if(gutter>width/2)gutter=2;
    char num[40];snprintf(num,sizeof(num),"%zu",index+1);
    if(gutter>2) label(x+gutter-2-(int)strlen(num),y,num,(int)strlen(num),CONIO_YELLOW,bg);
    if(gutter-1<width) at(x+gutter-1,y,'|',CONIO_DARKGRAY,bg);
    const LE_DiffLine *ln=&t->lines[index];
    int used=text_at(x+gutter,y,ln->data,ln->length,width-gutter,horizontal,fg,bg);
    if(changed && gutter+used+1<width) {
        const char *ending=eol_name(ln->eol);
        label(x+gutter+used+1,y,ending,width-gutter-used-1,CONIO_YELLOW,bg);
    }
    if(index==0&&t->bom&&gutter+used+9<width) label(x+width-6,y,"[BOM]",5,CONIO_YELLOW,bg);
}
static void draw_comparison(const Comparison *c,const char *left,const char *right,
                             size_t selected,size_t top,const size_t horizontal[2],int active,
                             int nested,int help,const char *message) {
    int w=conio_screenwidth(),h=conio_screenheight();
    conio_clrscr();conio_setcursor(CONIO_CURSOR_HIDDEN);
    if(w<36||h<7) {label(1,1,"Enlarge terminal (36x7 minimum); q quits",w,CONIO_WHITE,CONIO_BLACK);conio_refresh();return;}
    int lw=(w-1)/2,rx=lw+2,rw=w-rx+1,rows=h-4;
    fill(1,1,w,CONIO_WHITE,CONIO_BLUE);
    label(1,1,active==0?"> LEFT":"  LEFT",lw,CONIO_YELLOW,CONIO_BLUE);
    label(rx,1,active==1?"> RIGHT":"  RIGHT",rw,CONIO_YELLOW,CONIO_BLUE);
    label(1,2,left?left:"[absent]",lw,CONIO_LIGHTGRAY,CONIO_BLACK);
    label(rx,2,right?right:"[absent]",rw,CONIO_LIGHTGRAY,CONIO_BLACK);
    for(int r=0;r<rows;r++) {
        int y=r+3;at(lw+1,y,'|',CONIO_DARKGRAY,CONIO_BLACK);
        size_t index=top+(size_t)r;
        if(index>=c->diff.count) continue;
        const LE_DiffRow *row=&c->diff.rows[index];
        pane_line(&c->left,row->left,row,0,1,y,lw,horizontal[0],index==selected);
        pane_line(&c->right,row->right,row,1,rx,y,rw,horizontal[1],index==selected);
    }
    if(c->left.binary||c->right.binary) banner(4,c->diff.different?"Binary/non-UTF-8 inputs differ (content is not rendered).":"Binary/non-UTF-8 inputs are identical.",CONIO_BLACK);
    else if(!c->diff.count) banner(4,"Both files are empty.",CONIO_BLACK);
    char status[512];
    snprintf(status,sizeof(status),"LikeEdit DIFF | READ ONLY | %s | row %zu/%zu | change %zu/%zu%s",
      c->diff.different?"DIFFERENT":"EQUAL",c->diff.count?selected+1:0,c->diff.count,
      selected_hunk(&c->diff,selected),c->diff.hunk_count,c->diff.fallback?" | coarse diff (work limit)":"");
    banner(h-1,status,CONIO_BLUE);
    const char *keys=nested?"n/p change  Tab pane  arrows scroll  r refresh  ? help  q/Esc directory":"n/p change  Tab pane  arrows scroll  r refresh  ? help  q/Esc quit";
    banner(h,message&&*message?message:keys,CONIO_BLACK);
    if(help) {
        const char *lines[]={"DIFF VIEW HELP (press ? to close)","Up/Down or j/k: line; PgUp/PgDn: page; g/G: start/end",
          "n or ]c: next change; p or [c: previous change (wraps)","Left/Right or h/l: scroll active pane; Tab: switch pane",
          "0: reset horizontal scroll; r: reread inputs; q/Esc: return",
          "Red = old/left; blue = new/right; line endings shown on changes",
          "Diff mode is read-only. Use ordinary likeedit FILE to edit."};
        for(size_t i=0;i<sizeof(lines)/sizeof(lines[0])&&(int)i+3<h-1;i++) banner((int)i+3,lines[i],CONIO_BLUE);
    }
    conio_refresh();
}
static int file_view(Comparison *c,const char *left,const char *right,const Options *o,int nested) {
    size_t selected=0,top=0,horizontal[2]={0,0};int active=0,help=0,pending=0,errors=0;
    char message[256]={0};
    if(c->diff.hunk_count) selected=c->diff.hunks[0];
    for(;;) {
        int rows=conio_screenheight()-4;if(rows<1)rows=1;
        if(c->diff.count&&selected>=c->diff.count) selected=c->diff.count-1;
        if(selected<top)top=selected;
        if(selected>=top+(size_t)rows)top=selected-(size_t)rows+1;
        draw_comparison(c,left,right,selected,top,horizontal,active,nested,help,message);
        int key=conio_getwch();
        if(key<0) {errors=1;break;}
#ifndef LIKEEDIT_SYSTEM_CONIO
        if(key==CONIO_KEY_MOUSE) {
            ConioMouseEvent event;
            if(conio_getmouse(&event)||event.released)continue;
            if(event.button==4)selected=selected>3?selected-3:0;
            else if(event.button==5) {size_t last=c->diff.count?c->diff.count-1:0;selected=last-selected<3?last:selected+3;}
            else if(event.button==1&&event.y>=3&&event.y<conio_screenheight()-1) {
                size_t row=top+(size_t)(event.y-3);if(row<c->diff.count)selected=row;
                active=event.x>(conio_screenwidth()+1)/2;
            }
            continue;
        }
#endif
        if(key=='q'||key==27||key==17) break;
        if(key=='?'){help=!help;continue;}
        if(key==CONIO_KEY_RESIZE)continue;
        if(help) {help=0;continue;}
        message[0]=0;
        if(pending) {if(key=='c')key=pending=='['?'p':'n';pending=0;}
        if(key=='['||key==']'){pending=key;continue;}
        if(key==CONIO_KEY_UP||key=='k') {if(selected)selected--;}
        else if(key==CONIO_KEY_DOWN||key=='j') {if(selected+1<c->diff.count)selected++;}
        else if(key==CONIO_KEY_PAGEUP) selected=selected>(size_t)rows?selected-(size_t)rows:0;
        else if(key==CONIO_KEY_PAGEDOWN) {size_t last=c->diff.count?c->diff.count-1:0;selected=last-selected<(size_t)rows?last:selected+(size_t)rows;}
        else if(key=='g'||key==CONIO_KEY_HOME)selected=0;
        else if(key=='G'||key==CONIO_KEY_END)selected=c->diff.count?c->diff.count-1:0;
        else if(key=='n'||key=='p')selected=next_hunk(&c->diff,selected,key=='p');
        else if(key=='\t')active=!active;
        else if(key==CONIO_KEY_LEFT||key=='h')horizontal[active]=horizontal[active]>=4?horizontal[active]-4:0;
        else if(key==CONIO_KEY_RIGHT||key=='l') {if(horizontal[active]<LE_DIFF_MAX_BYTES)horizontal[active]+=4;}
        else if(key=='0')horizontal[active]=0;
        else if(key=='r') {
            Comparison fresh={0};
            if(comparison_load(left,right,o,&fresh,message,sizeof(message))) errors=1;
            else {comparison_free(c);*c=fresh;errors=0;selected=c->diff.hunk_count?c->diff.hunks[0]:0;top=0;snprintf(message,sizeof(message),"Inputs reloaded");}
        }
    }
    return errors?2:c->diff.different?1:0;
}
static int directory_indices(const LE_DirDiff *d,int filter,size_t **indices,size_t *count) {
    size_t *fresh=d->count?(size_t *)malloc(d->count*sizeof(*fresh)):NULL;
    if(d->count&&!fresh)return -1;
    size_t n=0;for(size_t i=0;i<d->count;i++)if(!filter||d->entries[i].status!=LE_DIR_IDENTICAL)fresh[n++]=i;
    free(*indices);*indices=fresh;*count=n;return 0;
}
static int status_color(LE_DirStatus s) {
    if(s==LE_DIR_IDENTICAL)return CONIO_LIGHTGRAY;
    if(s==LE_DIR_LEFT_ONLY)return CONIO_LIGHTRED;
    if(s==LE_DIR_RIGHT_ONLY)return CONIO_LIGHTCYAN;
    if(s==LE_DIR_ERROR)return CONIO_YELLOW;
    return CONIO_WHITE;
}
static void draw_directory(const LE_DirDiff *d,const Options *o,const size_t *indices,size_t count,
                            size_t selected,size_t top,size_t horizontal,int filter,int help,const char *message) {
    int w=conio_screenwidth(),h=conio_screenheight();
    conio_clrscr();conio_setcursor(CONIO_CURSOR_HIDDEN);
    if(w<36||h<7){label(1,1,"Enlarge terminal (36x7 minimum); q quits",w,CONIO_WHITE,CONIO_BLACK);conio_refresh();return;}
    banner(1,"LikeEdit DIRECTORY DIFF | READ ONLY | recursive",CONIO_BLUE);
    label(2,2,o->left,w/2-2,CONIO_LIGHTRED,CONIO_BLACK);
    label(w/2+1,2,o->right,w-w/2,CONIO_LIGHTCYAN,CONIO_BLACK);
    int rows=h-4;
    for(int r=0;r<rows;r++) {
        size_t visible=top+(size_t)r;if(visible>=count)break;
        const LE_DirEntry *e=&d->entries[indices[visible]];
        int bg=visible==selected?CONIO_BLUE:CONIO_BLACK;
        int fg=status_color(e->status);fill(1,r+3,w,fg,bg);
        at(1,r+3,visible==selected?'>':' ',CONIO_YELLOW,bg);
        char kind[32];snprintf(kind,sizeof(kind),"%-17s",le_dir_status_name(e->status));
        label(3,r+3,kind,17,fg,bg);
        int used=text_at(21,r+3,e->relative_path,strlen(e->relative_path),w-21,horizontal,fg,bg);
        if((e->left_type==LE_PATH_DIRECTORY||e->right_type==LE_PATH_DIRECTORY)&&21+used<w)at(21+used,r+3,'/',fg,bg);
    }
    if(!count)banner(4,filter?"No differences to display.":"Both directories are empty.",CONIO_BLACK);
    char status[256];snprintf(status,sizeof(status),"%zu entries | %zu differences | %zu errors | %s | selected %zu/%zu",
       d->count,d->differences,d->errors,filter?"differences only":"all entries",count?selected+1:0,count);
    banner(h-1,status,CONIO_BLUE);
    banner(h,message&&*message?message:"Enter view  f filter  n/p difference  arrows scroll  r rescan  ? help  q quit",CONIO_BLACK);
    if(help) {
        const char *lines[]={"DIRECTORY HELP (press ? to close)","Enter: compare file pair (one-sided text compares with empty)",
          "f: toggle all entries / differences; n/p: next/previous difference",
          "Up/Down or j/k: select; PgUp/PgDn: page; g/G: start/end",
          "Left/Right or h/l: scroll paths; 0: reset; r: rescan; q/Esc: quit",
          "Directories are recursive. Links are compared without following.",
          "Binary files get status only. Any scan error returns exit code 2."};
        for(size_t i=0;i<sizeof(lines)/sizeof(lines[0])&&(int)i+3<h-1;i++)banner((int)i+3,lines[i],CONIO_BLUE);
    }
    conio_refresh();
}
static size_t directory_next(const LE_DirDiff *d,const size_t *indices,size_t count,size_t current,int back) {
    if(!count)return 0;
    size_t at_index=current;
    for(size_t i=0;i<count;i++) {
        at_index=back?(at_index?at_index-1:count-1):(at_index+1)%count;
        if(d->entries[indices[at_index]].status!=LE_DIR_IDENTICAL)return at_index;
    }
    return current;
}
static int directory_view(LE_DirDiff *d,const Options *o) {
    size_t *indices=NULL,count=0,selected=0,top=0,horizontal=0;
    int filter=0,help=0,errors=0;char message[256]={0};
    if(directory_indices(d,filter,&indices,&count))return 2;
    for(;;) {
        int rows=conio_screenheight()-4;if(rows<1)rows=1;
        if(count&&selected>=count)selected=count-1;
        if(!count)selected=0;
        if(selected<top)top=selected;
        if(selected>=top+(size_t)rows)top=selected-(size_t)rows+1;
        draw_directory(d,o,indices,count,selected,top,horizontal,filter,help,message);
        int key=conio_getwch();if(key<0){errors=1;break;}
#ifndef LIKEEDIT_SYSTEM_CONIO
        if(key==CONIO_KEY_MOUSE) {
            ConioMouseEvent event;
            if(conio_getmouse(&event)||event.released)continue;
            if(event.button==4)selected=selected>3?selected-3:0;
            else if(event.button==5) {size_t last=count?count-1:0;selected=last-selected<3?last:selected+3;}
            else if(event.button==1&&event.y>=3&&event.y<conio_screenheight()-1) {
                size_t row=top+(size_t)(event.y-3);
                if(row>=count)continue;
                selected=row;
                if(event.clicks>=2)key=13;
            }
            if(key==CONIO_KEY_MOUSE)continue;
        }
#endif
        if(key=='q'||key==27||key==17)break;
        if(key=='?'){help=!help;continue;}
        if(key==CONIO_KEY_RESIZE)continue;
        if(help){help=0;continue;}
        message[0]=0;
        if(key==CONIO_KEY_UP||key=='k'){if(selected)selected--;}
        else if(key==CONIO_KEY_DOWN||key=='j'){if(selected+1<count)selected++;}
        else if(key==CONIO_KEY_PAGEUP)selected=selected>(size_t)rows?selected-(size_t)rows:0;
        else if(key==CONIO_KEY_PAGEDOWN){size_t last=count?count-1:0;selected=last-selected<(size_t)rows?last:selected+(size_t)rows;}
        else if(key=='g'||key==CONIO_KEY_HOME)selected=0;
        else if(key=='G'||key==CONIO_KEY_END)selected=count?count-1:0;
        else if(key=='n'||key=='p')selected=directory_next(d,indices,count,selected,key=='p');
        else if(key==CONIO_KEY_LEFT||key=='h')horizontal=horizontal>=4?horizontal-4:0;
        else if(key==CONIO_KEY_RIGHT||key=='l'){if(horizontal<LE_DIR_MAX_PATH_BYTES)horizontal+=4;}
        else if(key=='0')horizontal=0;
        else if(key=='f') {
            filter=!filter;selected=top=0;
            if(directory_indices(d,filter,&indices,&count)){errors=1;break;}
        } else if(key=='r') {
            LE_DirDiff fresh={0};
            if(le_dir_compare(o->left,o->right,&o->compare,&fresh,message,sizeof(message))) {le_dir_free(&fresh);errors=1;}
            else {le_dir_free(d);*d=fresh;selected=top=0;errors=0;if(directory_indices(d,filter,&indices,&count)){errors=1;break;}snprintf(message,sizeof(message),"Directory comparison refreshed");}
        } else if((key==10||key==13)&&count) {
            const LE_DirEntry *e=&d->entries[indices[selected]];
            if(e->status==LE_DIR_ERROR&&(e->left_type==LE_PATH_MISSING||e->right_type==LE_PATH_MISSING)) {
                snprintf(message,sizeof(message),"Cannot open incomplete comparison: %.190s",e->message?e->message:"Rescan after resolving the scan error.");
            } else if((e->left_type==LE_PATH_FILE||e->left_type==LE_PATH_MISSING)&&
               (e->right_type==LE_PATH_FILE||e->right_type==LE_PATH_MISSING)) {
                char *left=e->left_type==LE_PATH_FILE?le_path_join(o->left,e->relative_path):NULL;
                char *right=e->right_type==LE_PATH_FILE?le_path_join(o->right,e->relative_path):NULL;
                if((e->left_type==LE_PATH_FILE&&!left)||(e->right_type==LE_PATH_FILE&&!right)){snprintf(message,sizeof(message),"Out of memory");errors=1;}
                else {
                    Comparison c={0};
                    if(comparison_load(left,right,o,&c,message,sizeof(message)))errors=1;
                    else {
                        remember_comparison(&c,left,right);
                        int viewed=file_view(&c,left,right,o,1);
                        if(viewed==2)errors=1;
                        else if(e->left_type==LE_PATH_FILE&&e->right_type==LE_PATH_FILE) {
                            LE_DirEntry *updated=&d->entries[indices[selected]];
                            if(updated->status==LE_DIR_ERROR) {if(d->errors)d->errors--;}
                            else if(updated->status!=LE_DIR_IDENTICAL&&d->differences)d->differences--;
                            updated->status=!c.diff.different?LE_DIR_IDENTICAL:
                              (c.left.binary||c.right.binary)?LE_DIR_BINARY_DIFFERENT:LE_DIR_CHANGED;
                            if(updated->status!=LE_DIR_IDENTICAL)d->differences++;
                            free(updated->message);updated->message=NULL;
                        }
                        comparison_free(&c);
                    }
                }
                free(left);free(right);
                if(directory_indices(d,filter,&indices,&count)){errors=1;break;}
            } else snprintf(message,sizeof(message),"%s: %.180s",le_dir_status_name(e->status),e->message?e->message:"Select a regular file to open its diff.");
        }
    }
    free(indices);return (errors||d->errors)?2:d->differences?1:0;
}
static void report_status(const LE_DirEntry *e) {
    printf("%-17s ",le_dir_status_name(e->status));report_label(stdout,e->relative_path);
    if(e->left_type==LE_PATH_DIRECTORY||e->right_type==LE_PATH_DIRECTORY)putchar('/');
    if(e->message&&*e->message){fputs("  ",stdout);report_label(stdout,e->message);}
    putchar('\n');
}
static int directory_report(const LE_DirDiff *d,const Options *o) {
    int errors=d->errors!=0;
    for(size_t i=0;i<d->count;i++) {
        const LE_DirEntry *e=&d->entries[i];
        if(o->brief){report_status(e);continue;}
        if(e->status==LE_DIR_IDENTICAL)continue;
        if(e->status==LE_DIR_CHANGED&&e->left_type==LE_PATH_FILE&&e->right_type==LE_PATH_FILE) {
            char *left=le_path_join(o->left,e->relative_path),*right=le_path_join(o->right,e->relative_path);
            Comparison c={0};char error[256]={0};
            if(!left||!right||comparison_load(left,right,o,&c,error,sizeof(error))) {
                fputs("ERROR             ",stdout);report_label(stdout,e->relative_path);fputs("  ",stdout);report_label(stdout,error[0]?error:"Out of memory");putchar('\n');errors=1;
            } else {
                if(c.diff.fallback) {fputs("LikeEdit: coarse diff used for ",stderr);report_label(stderr,e->relative_path);fputc('\n',stderr);}
                if(le_diff_write_unified(stdout,&c.left,&c.right,&c.diff,left,right,o->context))errors=1;
                comparison_free(&c);
            }
            free(left);free(right);
        } else report_status(e);
    }
    if(fflush(stdout)||ferror(stdout))errors=1;
    return errors?2:d->differences?1:0;
}
int le_diff_main(int argc,char **argv) {
#ifndef _WIN32
    (void)signal(SIGPIPE,SIG_IGN);
#endif
    Options o;int parsed=parse(argc,argv,&o);if(parsed)return parsed<0?2:0;
    char error[256]={0};
    LE_PathType lt=le_path_type(o.left,error,sizeof(error));
    if(lt==LE_PATH_ERROR){fputs("LikeEdit: ",stderr);report_label(stderr,error);fputc('\n',stderr);return 2;}
    LE_PathType rt=le_path_type(o.right,error,sizeof(error));
    if(rt==LE_PATH_ERROR){fputs("LikeEdit: ",stderr);report_label(stderr,error);fputc('\n',stderr);return 2;}
    if(lt==LE_PATH_MISSING||rt==LE_PATH_MISSING){fputs("LikeEdit: both input paths must exist\n",stderr);return 2;}
    int directories=lt==LE_PATH_DIRECTORY&&rt==LE_PATH_DIRECTORY;
    if(!directories&&!(lt==LE_PATH_FILE&&rt==LE_PATH_FILE)) {
        fputs("LikeEdit: supply two regular files or two real directories (top-level links and special files are not supported)\n",stderr);return 2;
    }
    int interactive=!o.plain&&le_is_terminal();
    if(o.interactive&&!interactive){fputs("LikeEdit: --interactive requires a terminal for both input and output\n",stderr);return 2;}
#ifdef _WIN32
    if(!interactive) _setmode(_fileno(stdout),_O_BINARY);
#endif
    LE_DirDiff directory={0};Comparison comparison={0};
    if(directories) {
        if(le_dir_compare(o.left,o.right,&o.compare,&directory,error,sizeof(error))) {
            fputs("LikeEdit: ",stderr);report_label(stderr,error);fputc('\n',stderr);le_dir_free(&directory);return 2;
        }
    } else if(comparison_load(o.left,o.right,&o,&comparison,error,sizeof(error))) {
        fputs("LikeEdit: ",stderr);report_label(stderr,error);fputc('\n',stderr);return 2;
    }
    int result=0;
    if(!directories)remember_comparison(&comparison,o.left,o.right);
    if(interactive) {
        if(conio_init()!=CONIO_OK){fputs("LikeEdit: cannot initialize terminal\n",stderr);result=2;}
        else {le_enable_shortcuts();result=directories?directory_view(&directory,&o):file_view(&comparison,o.left,o.right,&o,0);conio_end();}
    } else if(directories)result=directory_report(&directory,&o);
    else {
        result=comparison.diff.different?1:0;
        if(o.brief){printf("%s: ",comparison.diff.different?"DIFFERENT":"IDENTICAL");report_label(stdout,o.left);fputs(" <> ",stdout);report_label(stdout,o.right);putchar('\n');}
        else {
            if(comparison.diff.fallback)fputs("LikeEdit: work limit reached; emitting a valid coarse diff\n",stderr);
            if(le_diff_write_unified(stdout,&comparison.left,&comparison.right,&comparison.diff,o.left,o.right,o.context))result=2;
        }
        if(fflush(stdout)||ferror(stdout))result=2;
    }
    comparison_free(&comparison);le_dir_free(&directory);return result;
}
