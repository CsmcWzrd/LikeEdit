#define _XOPEN_SOURCE 700
#include "editor.h"
#include "platform.h"
#include "diff_ui.h"
#include "history.h"
#include "history_window.h"
#ifdef LIKEEDIT_SYSTEM_CONIO
#include <conio.h>
#else
#include "compat_conio.h"
#endif
#include <ctype.h>
#include <limits.h>
#include <locale.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <wchar.h>
#include <wctype.h>

enum {MODE_COMMAND=0,MODE_EDIT=1};
enum {C_NORMAL=CONIO_LIGHTGRAY,C_COMMENT=CONIO_LIGHTGREEN,
      C_STRING=CONIO_YELLOW,C_KEYWORD=CONIO_LIGHTCYAN,
      C_NUMBER=CONIO_LIGHTMAGENTA,C_OP=CONIO_WHITE,C_DIRECTIVE=CONIO_LIGHTRED};
static const int syntax_colors[]={C_NORMAL,C_COMMENT,C_STRING,C_KEYWORD,C_NUMBER,C_OP,C_DIRECTIVE};

typedef struct {
    LE_Editor editor;
    int mode, picker, running, numbers;
    int pending_g,pending_d;
    size_t picker_index,picker_scroll;
    LE_History history;
    int history_open;
    size_t history_index,history_scroll;
    size_t tab_first,tab_count;
    struct {int first,last;size_t index;} tab_hits[LIKEEDIT_MAX_BUFFERS];
    const char *exe_path;
    char message[256];
} LE_App;

static int uniwidth(uint32_t cp,int col) {
    if(cp=='\t') return 4-(col%4);
    if(cp<32) return 1;
    int width=le_display_width(cp);
    return width>=0?width:1;
}
static int width_before(const LE_Line *line,size_t column) {
    size_t byte=0,used; uint32_t cp;
    int width=0;
    while(byte<line->bytes && column && le_utf8_decode(line->text+byte,line->bytes-byte,&cp,&used)) {
        width+=uniwidth(cp,width);byte+=used;column--;
    }
    return width;
}
static int screen_gutter(const LE_App *app,int width) {
    if(!app->numbers) return 0;
    size_t n=app->editor.count?app->editor.buffers[app->editor.active]->count:1;
    int digits=1;
    while(n>=10) {n/=10;digits++;}
    int result=digits+2;
    return result>width/2?0:result;
}
static void cell(int x,int y,uint32_t ch,int fg,int bg) {
    if(x<=0||y<=0||x>conio_screenwidth()||y>conio_screenheight()) return;
    if((ch<32&&ch!=' ')||(ch>=0x7f&&ch<0xa0)) ch='?';
#ifdef LIKEEDIT_SYSTEM_CONIO
    /* The original Conio library scrolls when output reaches the lower-right
       cell. Reserve that cell so a full-screen redraw retains the tab row. */
    if(y==conio_screenheight()) {
        int columns=le_display_width(ch);
        if(columns<1) columns=1;
        if(x+columns-1>=conio_screenwidth()) return;
    }
#endif
    conio_textbackground(bg);conio_textcolor(fg);conio_gotoxy(x,y);
#ifdef LIKEEDIT_SYSTEM_CONIO
    (void)conio_putwch((wchar_t)ch);
#else
    (void)conio_putcp(ch);
#endif
}
static void print_at(int x,int y,const char *msg,int fg,int bg,int max) {
    if(!msg||max<=0) return;
    size_t byte=0,len=strlen(msg);int column=0;
    while(byte<len&&column<max) {
        uint32_t cp;size_t used;
        if(!le_utf8_decode(msg+byte,len-byte,&cp,&used)){cp='?';used=1;}
        byte+=used;
        if(cp<32||(cp>=127&&cp<160))cp='?';
        int width=le_display_width(cp);
        if(width<1)continue;
        if(column+width>max)break;
        cell(x+column,y,cp,fg,bg);column+=width;
    }
}
static void clear_row(int y,int color) {
    int w=conio_screenwidth();
    conio_textbackground(color);conio_textcolor(CONIO_LIGHTGRAY);
    for(int i=1;i<=w;i++) cell(i,y,L' ',CONIO_LIGHTGRAY,color);
}
static int display_rows(void) {
    int h=conio_screenheight();return h>3?h-3:1;
}
static const char *base_name(const char *path) {
    if(!path)return "Untitled";
    const char *base=path;
    for(const char *p=path;*p;p++)if(*p=='/'||*p=='\\')base=p+1;
    return *base?base:path;
}
static void draw_tabs(LE_App *app,int width) {
    clear_row(1,CONIO_DARKGRAY);app->tab_count=0;
    if(width<4)return;
    int tabwidth=24,available=width-4;
    if(tabwidth>available)tabwidth=available;
    size_t shown=(size_t)(available/tabwidth);
    if(!shown)shown=1;
    if(app->tab_first>app->editor.active)app->tab_first=app->editor.active;
    if(app->editor.active>=app->tab_first+shown)app->tab_first=app->editor.active-shown+1;
    if(app->tab_first)cell(1,1,'<',CONIO_YELLOW,CONIO_DARKGRAY);
    int x=3;
    for(size_t i=app->tab_first;i<app->editor.count&&app->tab_count<shown;i++) {
        LE_Buffer *b=app->editor.buffers[i];int active=i==app->editor.active;
        int bg=active?CONIO_BLUE:CONIO_DARKGRAY;
        for(int c=0;c<tabwidth;c++)cell(x+c,1,' ',CONIO_WHITE,bg);
        char title[512];snprintf(title,sizeof(title)," %zu %s%s",i+1,base_name(b->path),b->dirty?" *":"");
        print_at(x,1,title,active?CONIO_WHITE:CONIO_LIGHTGRAY,bg,tabwidth-1);
        app->tab_hits[app->tab_count].first=x;
        app->tab_hits[app->tab_count].last=x+tabwidth-1;
        app->tab_hits[app->tab_count++].index=i;x+=tabwidth;
    }
    if(app->tab_first+app->tab_count<app->editor.count)cell(width,1,'>',CONIO_YELLOW,CONIO_DARKGRAY);
}
static int history_rows(void) {
    int n=conio_screenheight()-6;return n>0?n:1;
}
static void draw_history(LE_App *app,int width,int height) {
    for(int y=2;y<height-1;y++)clear_row(y,CONIO_BLUE);
    char title[160];snprintf(title,sizeof(title),"HISTORY | %zu / 8192 files | newest first | terminal window",app->history.count);
    print_at(2,2,title,CONIO_WHITE,CONIO_BLUE,width-2);
    print_at(2,3,"Double-click or Enter: open a new tab   Esc: close   PgUp/PgDn: scroll",CONIO_LIGHTGRAY,CONIO_BLUE,width-2);
    int rows=history_rows();
    if(app->history.count&&app->history_index>=app->history.count)app->history_index=app->history.count-1;
    if(app->history_index<app->history_scroll)app->history_scroll=app->history_index;
    if(app->history_index>=app->history_scroll+(size_t)rows)app->history_scroll=app->history_index-(size_t)rows+1;
    for(int row=0;row<rows;row++) {
        size_t index=app->history_scroll+(size_t)row;
        if(index>=app->history.count||row+4>=height-1)break;
        int selected=index==app->history_index;
        int bg=selected?CONIO_LIGHTGRAY:CONIO_BLUE,fg=selected?CONIO_BLACK:CONIO_WHITE;
        clear_row(row+4,bg);char number[32];snprintf(number,sizeof(number),"%c %4zu",selected?'>':' ',index+1);
        print_at(2,row+4,number,fg,bg,7);
        print_at(10,row+4,app->history.entries[index].path,fg,bg,width-10);
    }
    if(!app->history.count)print_at(3,5,"No history yet. Open or save a file to add it.",CONIO_WHITE,CONIO_BLUE,width-4);
}
static void ensure_visible(LE_App *app,int w,int rows) {
    LE_Buffer *b=le_current(&app->editor);
    if(!b) return;
    if(b->cy<b->sy) b->sy=b->cy;
    if(b->cy>=b->sy+(size_t)rows) b->sy=b->cy-(size_t)rows+1;
    int gutter=screen_gutter(app,w),avail=w-gutter;
    if(avail<1) avail=1;
    int cx=width_before(&b->lines[b->cy],b->cx);
    if((size_t)cx<b->sx) b->sx=(size_t)cx;
    if((size_t)cx>=b->sx+(size_t)avail) b->sx=(size_t)cx-(size_t)avail+1;
}
static void lex_skip_line(const char *lang,const LE_Line *line,int *comment) {
    int quote=0;
    for(size_t i=0;i<line->bytes;) {
        size_t n=1;
        (void)le_lex_class(lang,line->text,line->bytes,i,comment,&quote,&n);
        if(!n) n=1;
        i+=n;
    }
}
static void draw_textline(const LE_Line *line,const char *lang,int *block,
                          int x,int y,int avail,size_t offset) {
    int column=0,quoted=0;
    size_t i=0;
    while(i<line->bytes) {
        size_t token=1;
        int klass=le_lex_class(lang,line->text,line->bytes,i,block,&quoted,&token);
        int color=syntax_colors[(klass>=0&&klass<=6)?klass:0];
        size_t finish=i+token;
        if(finish>line->bytes) finish=line->bytes;
        while(i<finish) {
            size_t used=0;uint32_t cp=0;
            if(!le_utf8_decode(line->text+i,finish-i,&cp,&used)) {
                if(!le_utf8_decode(line->text+i,line->bytes-i,&cp,&used)) {i++;continue;}
            }
            if(cp=='\t') {
                int tab=uniwidth(cp,column);
                for(int j=0;j<tab;j++) {
                    if(column>=(int)offset && column-(int)offset<avail)
                        cell(x+column-(int)offset,y,L' ',color,CONIO_BLACK);
                    column++;
                }
            } else {
                int cw=uniwidth(cp,column);
                if(cw==0) {
                    /* Combining mark: draw on the prior cell where supported. */
                    if(column>(int)offset&&column-(int)offset<=avail)
                        cell(x+column-(int)offset-1,y,cp,color,CONIO_BLACK);
                } else {
                    if(column>=(int)offset&&column-(int)offset+cw<=avail)
                        cell(x+column-(int)offset,y,cp,color,CONIO_BLACK);
                    column+=cw;
                }
            }
            i+=used;
        }
    }
}
static void draw_picker(LE_App *app,int w,int rows) {
    int top=rows/2+2;
    if(top<1) top=1;
    int shown=rows-top;
    if(shown<1) return;
    for(int y=top;y<=rows;y++) clear_row(y,CONIO_BLUE);
    print_at(2,top,"OPEN FILES  (Up/Down, Enter to edit, Esc to cancel)",CONIO_WHITE,CONIO_BLUE,w-2);
    int listrows=shown;
    if((size_t)listrows>app->editor.count) listrows=(int)app->editor.count;
    if(app->picker_index<app->picker_scroll) app->picker_scroll=app->picker_index;
    if(app->picker_index>=app->picker_scroll+(size_t)listrows)
        app->picker_scroll=app->picker_index-(size_t)listrows+1;
    for(int row=0;row<listrows;row++) {
        size_t index=app->picker_scroll+(size_t)row;
        if(index>=app->editor.count) break;
        LE_Buffer *b=app->editor.buffers[index];
        int selected=index==app->picker_index;
        int bg=selected?CONIO_LIGHTGRAY:CONIO_BLUE;
        int fg=selected?CONIO_BLACK:CONIO_WHITE;
        int y=top+1+row;
        if(y>rows) break;
        for(int i=1;i<=w;i++) cell(i,y,' ',fg,bg);
        char label[512];
        snprintf(label,sizeof(label),"%c %3lu  %s%s",selected?'>':' ',
                 (unsigned long)(index+1),b->path?b->path:"[No Name]",b->dirty?" [+]":"");
        print_at(2,y,label,fg,bg,w-2);
    }
}
static void redraw(LE_App *app) {
    int w=conio_screenwidth(),h=conio_screenheight();
    if(w<=0||h<=0) return;
    if(w<20||h<6) {
        conio_clrscr();print_at(1,1,"Enlarge terminal; Ctrl+Q quits",CONIO_WHITE,CONIO_BLACK,w);
        conio_refresh();return;
    }
    int rows=display_rows();
    LE_Buffer *b=le_current(&app->editor);
    if(!b) return;
    ensure_visible(app,w,rows);
    conio_clrscr();
    draw_tabs(app,w);
    int gutter=screen_gutter(app,w);
    const char *lang=le_language(b->path);
    int block=0;
    for(size_t i=0;i<b->sy&&i<b->count;i++) lex_skip_line(lang,&b->lines[i],&block);
    for(int row=0;row<rows&&!app->history_open;row++) {
        int y=row+2;size_t line=b->sy+(size_t)row;
        if(line>=b->count) {
            cell(1,y,L'~',CONIO_DARKGRAY,CONIO_BLACK);continue;
        }
        if(gutter) {
            char num[40];
            snprintf(num,sizeof(num),"%lu",(unsigned long)(line+1));
            int pad=gutter-(int)strlen(num)-1;
            for(int c=1;c<=pad;c++) cell(c,y,L' ',CONIO_DARKGRAY,CONIO_BLACK);
            print_at(pad+1,y,num,CONIO_DARKGRAY,CONIO_BLACK,gutter-pad-1);
            cell(gutter,y,L' ',CONIO_DARKGRAY,CONIO_BLACK);
        }
        draw_textline(&b->lines[line],lang,&block,gutter+1,y,w-gutter,b->sx);
    }
    if(app->picker) draw_picker(app,w,rows+1);
    if(app->history_open) draw_history(app,w,h);
    if(h>=2) {
        clear_row(h-1,CONIO_BLUE);
        char status[512];
        snprintf(status,sizeof(status)," LikeEdit [%s] %s%s  %s  %lu:%lu  %lu/%lu ",
                app->mode==MODE_EDIT?"EDIT":"COMMAND",b->path?b->path:"[No Name]",
                b->dirty?" [+]":"",lang,(unsigned long)(b->cy+1),
                (unsigned long)(b->cx+1),(unsigned long)(app->editor.active+1),
                (unsigned long)app->editor.count);
        print_at(1,h-1,status,CONIO_WHITE,CONIO_BLUE,w);
    }
    clear_row(h,CONIO_BLACK);
    print_at(1,h,app->message[0]?app->message:
      " :history  :history clear  F6/F7: tabs  Ctrl+T: files  Ctrl+S: save  :help",
      CONIO_LIGHTGRAY,CONIO_BLACK,w);
    conio_setcursor(CONIO_CURSOR_NORMAL);
    if(!app->picker&&!app->history_open) {
        int x=gutter+1+width_before(&b->lines[b->cy],b->cx)-(int)b->sx;
        int y=2+(int)(b->cy-b->sy);
        if(x<1) x=1;
        if(x>w) x=w;
        if(y<2) y=2;
        if(y>rows+1) y=rows+1;
        conio_gotoxy(x,y);
    } else conio_setcursor(CONIO_CURSOR_HIDDEN);
    conio_refresh();
}
static void say(LE_App *app,const char *message) {
    snprintf(app->message,sizeof(app->message),"%s",message?message:"");
}
static void remember_file(LE_App *app,const char *path) {
    LE_FileInfo info;char error[200]={0};
    if(!path||le_file_info(path,1,&info)||info.kind!=LE_FILE_REGULAR)return;
    if(le_history_record(NULL,path,error,sizeof(error))) {
        snprintf(app->message,sizeof(app->message),"File ready; history could not be saved: %.190s",error);
    }
}
static void close_history(LE_App *app) {
    app->history_open=0;app->history_index=app->history_scroll=0;
    le_history_free(&app->history);
}
static void open_history_entry(LE_App *app,size_t selected) {
    char error[256]={0};LE_FileInfo info;
    if(selected>=app->history.count)return;
    const char *path=app->history.entries[selected].path;
    if(le_file_info(path,1,&info)||info.kind!=LE_FILE_REGULAR) {
        snprintf(error,sizeof(error),"History file is unavailable: %.210s",path);say(app,error);return;
    }
    if(le_editor_open_new_tab(&app->editor,path,error,sizeof(error))) {
        say(app,error[0]?error:"Cannot open another editor tab");return;
    }
    snprintf(app->message,sizeof(app->message),"Opened history file in new tab %zu",app->editor.count);
    remember_file(app,path);
    close_history(app);app->picker=0;app->mode=MODE_EDIT;
    app->pending_g=app->pending_d=0;
}
static void show_history(LE_App *app,int terminal) {
    char error[256]={0};close_history(app);
    if(le_history_load(&app->history,NULL,error,sizeof(error))) {
        snprintf(app->message,sizeof(app->message),"History: %.170s (use :history clear to reset)",error);return;
    }
    app->history_open=1;app->history_index=app->history_scroll=0;app->picker=0;
    if(!terminal) {
        size_t selected=0;
        conio_refresh();
        int result=le_history_window(&app->history,app->exe_path,&selected,error,sizeof(error));
        if(result==1) {open_history_entry(app,selected);return;}
        if(result==0) {close_history(app);say(app,"History closed");return;}
        snprintf(app->message,sizeof(app->message),"History GUI unavailable; terminal list shown. %.165s",error);return;
    }
    say(app,"History: choose a file; Enter or double-click opens it in a new tab");
}
static int ascii_word(const char *text,const char *word,const char **tail) {
    while(*word) {
        unsigned char c=(unsigned char)*text;
        if(c>='A'&&c<='Z')c=(unsigned char)(c+('a'-'A'));
        if(c!=(unsigned char)*word++)return 0;
        text++;
    }
    if(*text&&*text!=' '&&*text!='\t')return 0;
    while(*text==' '||*text=='\t')text++;
    if(tail)*tail=text;
    return 1;
}
static int history_command(LE_App *app,const char *command) {
    const char *tail,*end;
    if(!ascii_word(command,"history",&tail))return 0;
    if(!*tail)show_history(app,0);
    else if(ascii_word(tail,"clear",&end)&&!*end) {
        char error[256]={0};
        if(le_history_clear(NULL,error,sizeof(error)))say(app,error[0]?error:"History clear failed");
        else {close_history(app);say(app,"History cleared (0 / 8192 files)");}
    } else if(ascii_word(tail,"text",&end)&&!*end)show_history(app,1);
    else say(app,"Use :history, :history clear, or :history text");
    return 1;
}
static int append_wchar(char *str,size_t cap,size_t *bytes,int key) {
    if(key<0||key>0x10ffff|| (key>=0xd800&&key<=0xdfff)) return -1;
    unsigned char tmp[4]; size_t used;
    uint32_t cp=(uint32_t)key;
    if(cp<0x80) {tmp[0]=(unsigned char)cp;used=1;}
    else if(cp<0x800) {tmp[0]=(unsigned char)(0xc0|(cp>>6));tmp[1]=(unsigned char)(0x80|(cp&63));used=2;}
    else if(cp<0x10000) {tmp[0]=(unsigned char)(0xe0|(cp>>12));tmp[1]=(unsigned char)(0x80|((cp>>6)&63));tmp[2]=(unsigned char)(0x80|(cp&63));used=3;}
    else {tmp[0]=(unsigned char)(0xf0|(cp>>18));tmp[1]=(unsigned char)(0x80|((cp>>12)&63));tmp[2]=(unsigned char)(0x80|((cp>>6)&63));tmp[3]=(unsigned char)(0x80|(cp&63));used=4;}
    if(*bytes+used>=cap) return -1;
    memcpy(str+*bytes,tmp,used);*bytes+=used;str[*bytes]=0;return 0;
}
static void pop_utf8(char *s,size_t *n) {
    if(!*n) return;
    size_t k=*n-1;
    while(k>0&&(((unsigned char)s[k]&0xc0)==0x80)) k--;
    s[k]=0;*n=k;
}
static int prompt(LE_App *app,const char *name,char *out,size_t cap) {
    (void)app;
    size_t n=0;out[0]=0;
    int h=conio_screenheight(),w=conio_screenwidth();
    for(;;) {
        clear_row(h,CONIO_BLUE);
        print_at(1,h,name,CONIO_WHITE,CONIO_BLUE,w);
        int left=(int)strlen(name)+1;
        print_at(left,h,out,CONIO_YELLOW,CONIO_BLUE,w-left+1);
        int x=left+(int)le_line_columns(&(LE_Line){.text=out,.bytes=n});
        if(x>w)x=w;
        conio_setcursor(CONIO_CURSOR_NORMAL);
        conio_gotoxy(x,h);conio_refresh();
        int key=conio_getwch();
        if(key<0||key==27) return 0;
        if(key==CONIO_KEY_RESIZE) {h=conio_screenheight();w=conio_screenwidth();continue;}
        if(key==10||key==13) return 1;
        if(key==8||key==127) {pop_utf8(out,&n);continue;}
        if(key>=32 && key<CONIO_KEY_BASE) (void)append_wchar(out,cap,&n,key);
    }
}
static int save_current(LE_App *app,const char *explicit_path) {
    LE_Buffer *b=le_current(&app->editor);
    char path[4096],err[256]={0};
    if(!explicit_path && !b->path) {
        if(!prompt(app,"Save as: ",path,sizeof(path))) {say(app,"Save cancelled");return 0;}
        explicit_path=path;
    }
    if(le_buffer_save(b,explicit_path,err,sizeof(err))) {
        say(app,err[0]?err:"Save failed");
        return 0;
    }
    say(app,"File saved");
    remember_file(app,b->path);
    return 1;
}
static void open_path(LE_App *app,const char *path) {
    char err[256]={0};
    if(!*path) {say(app,"Filename required");return;}
    if(le_editor_open(&app->editor,path,err,sizeof(err))) say(app,err[0]?err:"Open failed");
    else {say(app,"");app->mode=MODE_EDIT;remember_file(app,le_current(&app->editor)->path);}
}
static void open_prompt(LE_App *app) {
    char name[4096];
    if(prompt(app,"Open file: ",name,sizeof(name))) open_path(app,name);
    else say(app,"Open cancelled");
}
static void picker_open(LE_App *app) {
    app->picker=1;app->picker_index=app->editor.active;app->picker_scroll=0;
    say(app,"Choose a file; Enter switches to it in EDIT mode");
}
static void ex_command(LE_App *app,const char *command) {
    char err[256]={0};
    while(*command==' ')command++;
    if(history_command(app,command))return;
    if(!strcmp(command,"q")) {
        if(le_editor_dirty(&app->editor)) say(app,"Unsaved changes; use :q! to discard");
        else app->running=0;
    } else if(!strcmp(command,"q!")) app->running=0;
    else if(!strcmp(command,"wq")||!strcmp(command,"x")) {
        if(save_current(app,NULL)) {
            if(!le_editor_dirty(&app->editor)) app->running=0;
            else if(!le_current(&app->editor)->dirty) say(app,"Other buffers have unsaved changes");
        }
    } else if(!strcmp(command,"w")) save_current(app,NULL);
    else if(!strncmp(command,"w ",2)) save_current(app,command+2);
    else if(!strncmp(command,"e ",2)) open_path(app,command+2);
    else if(!strcmp(command,"new")) {
        if(le_editor_new(&app->editor)) say(app,"Cannot create buffer");
        else {app->mode=MODE_EDIT;say(app,"");}
    } else if(!strcmp(command,"bn")||!strcmp(command,"bp")) {
        size_t n=app->editor.count,cur=app->editor.active;
        le_editor_switch(&app->editor,!strcmp(command,"bn")?(cur+1)%n:(cur+n-1)%n);
        say(app,"");
    } else if(!strcmp(command,"bd")||!strcmp(command,"bd!")) {
        if(le_editor_close(&app->editor,!strcmp(command,"bd!")))
            say(app,"Buffer modified; use :bd! to discard");
        else say(app,"Buffer closed");
    } else if(!strcmp(command,"buffers")||!strcmp(command,"ls")) picker_open(app);
    else if(!strcmp(command,"set number")) {app->numbers=1;say(app,"Line numbers enabled");}
    else if(!strcmp(command,"set nonumber")) {app->numbers=0;say(app,"Line numbers disabled");}
    else if(!strcmp(command,"help"))
        say(app,"i edit  h/j/k/l move  :w :q :q! :buffers  :history  :history clear  F6/F7 tabs");
    else {snprintf(err,sizeof(err),"Unknown command: %.220s",command);say(app,err);}
}
static void handle_nav(LE_App *app,int k) {
    LE_Buffer *b=le_current(&app->editor);
    long x=(long)b->cx,y=(long)b->cy;
    switch(k) {
        case CONIO_KEY_LEFT:x--;break;
        case CONIO_KEY_RIGHT:x++;break;
        case CONIO_KEY_UP:y--;break;
        case CONIO_KEY_DOWN:y++;break;
        case CONIO_KEY_HOME:x=0;break;
        case CONIO_KEY_END:x=(long)le_line_columns(&b->lines[b->cy]);break;
        case CONIO_KEY_PAGEUP:y-=display_rows();break;
        case CONIO_KEY_PAGEDOWN:y+=display_rows();break;
        default:return;
    }
    le_move(b,x,y);
}
static void input_command(LE_App *app,int k) {
    LE_Buffer *b=le_current(&app->editor);
    if(app->pending_g) {
        app->pending_g=0;
        if(k=='g') {le_move(b,(long)b->cx,0);return;}
    }
    if(app->pending_d) {
        app->pending_d=0;
        if(k=='d') {le_delete_line(b);return;}
    }
    switch(k) {
        case 'i':app->mode=MODE_EDIT;return;
        case 'a':le_move(b,(long)b->cx+1,(long)b->cy);app->mode=MODE_EDIT;return;
        case 'I':le_move(b,0,(long)b->cy);app->mode=MODE_EDIT;return;
        case 'A':le_move(b,(long)le_line_columns(&b->lines[b->cy]),(long)b->cy);app->mode=MODE_EDIT;return;
        case 'h':le_move(b,(long)b->cx-1,(long)b->cy);return;
        case 'j':le_move(b,(long)b->cx,(long)b->cy+1);return;
        case 'k':le_move(b,(long)b->cx,(long)b->cy-1);return;
        case 'l':le_move(b,(long)b->cx+1,(long)b->cy);return;
        case '0':le_move(b,0,(long)b->cy);return;
        case '$':le_move(b,(long)le_line_columns(&b->lines[b->cy]),(long)b->cy);return;
        case 'G':le_move(b,(long)b->cx,(long)b->count-1);return;
        case 'g':app->pending_g=1;return;
        case 'd':app->pending_d=1;return;
        case 'x':(void)le_delete(b);return;
        case 'o':(void)le_open_line(b,0);app->mode=MODE_EDIT;return;
        case 'O':(void)le_open_line(b,1);app->mode=MODE_EDIT;return;
        case ':': {
            char cmd[4096];
            if(prompt(app,":",cmd,sizeof(cmd))) ex_command(app,cmd);
            return;
        }
        default:break;
    }
    handle_nav(app,k);
}
static void input_edit(LE_App *app,int k) {
    LE_Buffer *b=le_current(&app->editor);
    if(k==27) {app->mode=MODE_COMMAND;return;}
    if(k==8||k==127) {(void)le_backspace(b);return;}
    if(k==CONIO_KEY_DELETE) {(void)le_delete(b);return;}
    if(k==10||k==13) {(void)le_split(b);return;}
    if(k=='\t') {(void)le_insert(b,"\t",1);return;}
    if(k>=32&&k<CONIO_KEY_BASE) {
        char out[MB_LEN_MAX+1]={0};size_t n=0;
        if(append_wchar(out,sizeof(out),&n,k)==0) (void)le_insert(b,out,n);
        return;
    }
    handle_nav(app,k);
}
static void handle_picker(LE_App *app,int k) {
    if(k==27) {app->picker=0;app->mode=MODE_COMMAND;say(app,"");return;}
    if(k==CONIO_KEY_UP||k=='k') {
        if(app->picker_index)app->picker_index--;
    } else if(k==CONIO_KEY_DOWN||k=='j') {
        if(app->picker_index+1<app->editor.count)app->picker_index++;
    } else if(k=='\n'||k=='\r') {
        le_editor_switch(&app->editor,app->picker_index);
        app->picker=0;app->mode=MODE_EDIT;say(app,"");
    }
}
static void handle_history(LE_App *app,int key) {
    size_t count=app->history.count,step=(size_t)history_rows();
    if(key==27||key=='q'||key==17) {close_history(app);say(app,"History closed");return;}
    if(key==':') {
        char command[4096];if(prompt(app,":",command,sizeof(command)))ex_command(app,command);
        return;
    }
    if(key==CONIO_KEY_UP||key=='k') {if(app->history_index)app->history_index--;}
    else if(key==CONIO_KEY_DOWN||key=='j') {if(app->history_index+1<count)app->history_index++;}
    else if(key==CONIO_KEY_PAGEUP)app->history_index=app->history_index>step?app->history_index-step:0;
    else if(key==CONIO_KEY_PAGEDOWN) {
        size_t last=count?count-1:0;app->history_index=last-app->history_index<step?last:app->history_index+step;
    } else if(key=='g'||key==CONIO_KEY_HOME)app->history_index=0;
    else if(key=='G'||key==CONIO_KEY_END)app->history_index=count?count-1:0;
    else if(key==10||key==13)open_history_entry(app,app->history_index);
}
#ifndef LIKEEDIT_SYSTEM_CONIO
static void handle_mouse(LE_App *app) {
    ConioMouseEvent event;if(conio_getmouse(&event)||event.released)return;
    if(event.x<1||event.y<1||event.x>conio_screenwidth()||event.y>conio_screenheight())return;
    if(app->history_open) {
        if(event.button==4||event.button==5) {
            for(int i=0;i<3;i++)handle_history(app,event.button==4?CONIO_KEY_UP:CONIO_KEY_DOWN);
        } else if(event.button==1&&event.y>=4&&event.y<4+history_rows()) {
            size_t selected=app->history_scroll+(size_t)(event.y-4);
            if(selected<app->history.count) {
                app->history_index=selected;
                if(event.clicks>=2)open_history_entry(app,selected);
            }
        }
        return;
    }
    if(app->picker)return;
    if(event.y==1) {
        if(event.button==4||event.button==5) {
            size_t count=app->editor.count,index=app->editor.active;
            if(count)le_editor_switch(&app->editor,event.button==4?(index+count-1)%count:(index+1)%count);
        } else if(event.button==1) {
            if(event.x==1&&app->tab_first)le_editor_switch(&app->editor,app->tab_first-1);
            else if(event.x==conio_screenwidth()&&app->tab_first+app->tab_count<app->editor.count)
                le_editor_switch(&app->editor,app->tab_first+app->tab_count);
            else for(size_t i=0;i<app->tab_count;i++)if(event.x>=app->tab_hits[i].first&&event.x<=app->tab_hits[i].last) {
                le_editor_switch(&app->editor,app->tab_hits[i].index);break;
            }
        }
        return;
    }
    LE_Buffer *buffer=le_current(&app->editor);if(!buffer)return;
    if(event.button==4||event.button==5) {
        le_move(buffer,(long)buffer->cx,(long)buffer->cy+(event.button==4?-3:3));return;
    }
    if(event.button==1&&event.y>=2&&event.y<=display_rows()+1) {
        size_t line=buffer->sy+(size_t)(event.y-2);if(line>=buffer->count)return;
        int wanted=event.x-screen_gutter(app,conio_screenwidth())-1+(int)buffer->sx;
        if(wanted<0)wanted=0;
        const LE_Line *text=&buffer->lines[line];size_t byte=0,column=0;int screen_column=0;
        while(byte<text->bytes) {
            uint32_t cp;size_t used;
            if(!le_utf8_decode(text->text+byte,text->bytes-byte,&cp,&used))break;
            int width=uniwidth(cp,screen_column);
            if(screen_column+width>wanted)break;
            screen_column+=width;column++;byte+=used;
        }
        le_move(buffer,(long)column,(long)line);
    }
}
#endif
static void on_key(LE_App *app,int key) {
#ifndef LIKEEDIT_SYSTEM_CONIO
    if(key==CONIO_KEY_MOUSE) {handle_mouse(app);return;}
#endif
    if(app->history_open) {handle_history(app,key);return;}
    if(app->picker) {handle_picker(app,key);return;}
    if(key==CONIO_KEY_RESIZE||key<0) return;
    if(key==CONIO_KEY_F6||key==CONIO_KEY_F7) {
        size_t count=app->editor.count,index=app->editor.active;
        if(count)le_editor_switch(&app->editor,key==CONIO_KEY_F6?(index+1)%count:(index+count-1)%count);
        say(app,"");return;
    }
    if(key==20 && app->mode==MODE_COMMAND) {picker_open(app);return;}
    if(key==19) {save_current(app,NULL);return;}
    if(key==15) {open_prompt(app);return;}
    if(key==14) {
        if(le_editor_new(&app->editor)) say(app,"Cannot open new buffer");
        else {app->mode=MODE_EDIT;say(app,"");}
        return;
    }
    if(key==17) {
        if(le_editor_dirty(&app->editor)) say(app,"Unsaved buffers; use :q! in COMMAND mode to discard");
        else app->running=0;
        return;
    }
    if(app->mode==MODE_EDIT) input_edit(app,key);
    else input_command(app,key);
}
static void usage(const char *exe) {
    printf("LikeEdit 1.4.0 - cross-platform UTF-8 console editor and diff viewer\n"
           "Usage: %s [--] [file ...]\n"
           "       %s -d [options] left-path right-path\n"
           "       %s --version | --help\n"
           "COMMAND: i/a/I/A, h/j/k/l, gg/G, 0/$, x/dd, o/O, :w, :q, :q!, :buffers\n"
           "EDIT: typing, Enter, Backspace, Delete; Esc for COMMAND\n"
           "Both: Ctrl+S save, Ctrl+O open, Ctrl+N new, Ctrl+Q quit\n"
           "COMMAND: Ctrl+T file selector; :history GUI, :history clear, :history text\n"
           "History: 8192 recent files; double-click opens a new tab; F6/F7 switch tabs\n\n",exe,exe,exe);
    le_diff_usage(exe);
}
int main(int argc,char **argv) {
    if(le_utf8_args(&argc,&argv)) {fprintf(stderr,"LikeEdit: cannot decode command line\n");return 2;}
    atexit(le_free_args);
    setlocale(LC_CTYPE,"");
    if(argc>1&&(!strcmp(argv[1],"-d")||!strcmp(argv[1],"--diff")))
        return le_diff_main(argc-2,argv+2);
    if(argc>1&&!strcmp(argv[1],"--version")) {puts("LikeEdit 1.4.0");return 0;}
    LE_App app={0};le_editor_init(&app.editor);
    le_history_init(&app.history);app.exe_path=argv[0];
    if(argc>1&&(!strcmp(argv[1],"--help")||!strcmp(argv[1],"-h"))) {usage(argv[0]);return 0;}
    app.running=1;app.numbers=1;
    int failures=0,first=1;
    if(argc>1&&!strcmp(argv[1],"--")) first=2;
    else for(int i=1;i<argc;i++) if(argv[i][0]=='-'&&argv[i][1]) {
        fprintf(stderr,"LikeEdit: unknown editor option: %s (use -- before filenames beginning with '-')\n",argv[i]);
        le_editor_free(&app.editor);return 2;
    }
    for(int i=first;i<argc;i++) {
        char err[256]={0};
        if(le_editor_open(&app.editor,argv[i],err,sizeof(err))) {
            fprintf(stderr,"LikeEdit: %s: %s\n",argv[i],err[0]?err:"cannot open");
            failures++;
        }
    }
    if(!app.editor.count&&le_editor_new(&app.editor)) {fprintf(stderr,"Out of memory\n");return 1;}
    if(conio_init()!=CONIO_OK) {
        fprintf(stderr,"LikeEdit editing requires an interactive terminal. Use -d for non-interactive comparisons.\n");
        le_editor_free(&app.editor);return 1;
    }
    setlocale(LC_CTYPE,"");
    le_enable_shortcuts();
    for(size_t i=0;i<app.editor.count;i++)remember_file(&app,app.editor.buffers[i]->path);
    while(app.running) {
        redraw(&app);
        int key=conio_getwch();
        if(key<0) {failures++;break;}
        on_key(&app,key);
    }
    conio_end();close_history(&app);le_editor_free(&app.editor);
    return failures?2:0;
}
