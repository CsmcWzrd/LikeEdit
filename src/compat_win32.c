#ifdef _WIN32
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include "compat_conio.h"
#include "platform.h"
#include <stdint.h>
#include <stdlib.h>
#include <string.h>

/* Native Windows console implementation; no PDCurses dependency. */
static HANDLE input_handle,original_output,screen;
static DWORD original_input_mode;
static CONSOLE_CURSOR_INFO original_cursor;
static CHAR_INFO *cells;
static int width=80,height=25,cx,cy,fg=7,bg=0,started;
static int repeat_key,repeat_left;
static WCHAR pending_high;
static ConioMouseEvent latest_mouse_event;
static DWORD last_buttons;
static size_t last_base=SIZE_MAX;
static WORD attributes(void){return (WORD)((fg&15)|((bg&15)<<4));}
static int resize_frame(int w,int h) {
    CHAR_INFO *fresh;
    if(w<1||h<1||w>32767||h>32767)return -1;
    if((size_t)w>SIZE_MAX/(size_t)h/sizeof(*cells))return -1;
    fresh=(CHAR_INFO *)malloc((size_t)w*(size_t)h*sizeof(*fresh));if(!fresh)return -1;
    for(size_t i=0;i<(size_t)w*(size_t)h;i++) {
        fresh[i].Char.UnicodeChar=L' ';fresh[i].Attributes=attributes();
    }
    free(cells);cells=fresh;width=w;height=h;cx=cy=0;last_base=SIZE_MAX;return 0;
}
static BOOL WINAPI control_handler(DWORD event) {
    if(event==CTRL_CLOSE_EVENT||event==CTRL_LOGOFF_EVENT||event==CTRL_SHUTDOWN_EVENT) {
        /* Console close notifications run on another thread. Restore terminal
           state without freeing the frame while the drawing thread uses it. */
        if(started) {
            SetConsoleMode(input_handle,original_input_mode);
            SetConsoleActiveScreenBuffer(original_output);
            SetConsoleCursorInfo(original_output,&original_cursor);
        }
        return FALSE;
    }
    return FALSE;
}
int conio_init(void) {
    CONSOLE_SCREEN_BUFFER_INFO info;
    if(started)return CONIO_OK;
    if(!le_is_terminal())return CONIO_ERROR;
    input_handle=GetStdHandle(STD_INPUT_HANDLE);original_output=GetStdHandle(STD_OUTPUT_HANDLE);
    if(!GetConsoleMode(input_handle,&original_input_mode)||!GetConsoleScreenBufferInfo(original_output,&info))return CONIO_ERROR;
    GetConsoleCursorInfo(original_output,&original_cursor);
    screen=CreateConsoleScreenBuffer(GENERIC_READ|GENERIC_WRITE,FILE_SHARE_READ|FILE_SHARE_WRITE,NULL,CONSOLE_TEXTMODE_BUFFER,NULL);
    if(screen==INVALID_HANDLE_VALUE)return CONIO_ERROR;
    int w=info.srWindow.Right-info.srWindow.Left+1,h=info.srWindow.Bottom-info.srWindow.Top+1;
    if(resize_frame(w,h)){CloseHandle(screen);return CONIO_ERROR;}
    SMALL_RECT small={0,0,0,0};COORD size={(SHORT)w,(SHORT)h};SMALL_RECT window={0,0,(SHORT)(w-1),(SHORT)(h-1)};
    SetConsoleWindowInfo(screen,TRUE,&small);SetConsoleScreenBufferSize(screen,size);SetConsoleWindowInfo(screen,TRUE,&window);
    if(!SetConsoleMode(input_handle,ENABLE_EXTENDED_FLAGS|ENABLE_WINDOW_INPUT|ENABLE_MOUSE_INPUT)||!SetConsoleActiveScreenBuffer(screen)) {
        SetConsoleMode(input_handle,original_input_mode);CloseHandle(screen);free(cells);cells=NULL;return CONIO_ERROR;
    }
    repeat_left=0;pending_high=0;last_buttons=0;memset(&latest_mouse_event,0,sizeof(latest_mouse_event));
    started=1;SetConsoleCtrlHandler(control_handler,TRUE);return CONIO_OK;
}
void conio_end(void) {
    if(!started)return;started=0;
    SetConsoleMode(input_handle,original_input_mode);
    SetConsoleActiveScreenBuffer(original_output);SetConsoleCursorInfo(original_output,&original_cursor);
    CloseHandle(screen);free(cells);cells=NULL;SetConsoleCtrlHandler(control_handler,FALSE);
}
int conio_refresh(void) {
    CONSOLE_SCREEN_BUFFER_INFO info;
    if(!GetConsoleScreenBufferInfo(screen,&info))return -1;
    SHORT ox=info.srWindow.Left,oy=info.srWindow.Top;
    COORD size={(SHORT)width,(SHORT)height},origin={0,0};
    SMALL_RECT area={ox,oy,(SHORT)(ox+width-1),(SHORT)(oy+height-1)};
    if(!WriteConsoleOutputW(screen,cells,size,origin,&area))return -1;
    COORD cursor={(SHORT)(ox+(cx<width?cx:width-1)),(SHORT)(oy+(cy<height?cy:height-1))};
    SetConsoleCursorPosition(screen,cursor);return 0;
}
int conio_clrscr(void) {
    for(size_t i=0;i<(size_t)width*(size_t)height;i++) {
        cells[i].Char.UnicodeChar=L' ';cells[i].Attributes=attributes();
    }
    cx=cy=0;last_base=SIZE_MAX;return 0;
}
int conio_gotoxy(int x,int y){if(x<1||y<1||x>width||y>height)return -1;cx=x-1;cy=y-1;return 0;}
int conio_screenwidth(void){return width;}
int conio_screenheight(void){return height;}
int conio_textcolor(int color){fg=color&15;return 0;}
int conio_textbackground(int color){bg=color&15;return 0;}
int conio_setcursor(int cursor) {
    CONSOLE_CURSOR_INFO info;info.bVisible=cursor!=CONIO_CURSOR_HIDDEN;info.dwSize=cursor==CONIO_CURSOR_BLOCK?100:25;
    return SetConsoleCursorInfo(screen,&info)?0:-1;
}
int conio_putcp(uint32_t cp) {
    size_t pos;
    /* Compose a BMP mark where Windows provides a precomposed scalar. A cell
       cannot retain arbitrary grapheme sequences: otherwise keep the base. */
    if(le_display_width(cp)==0) {
        if(cp<=0xffff&&last_base<(size_t)width*(size_t)height) {
            WCHAR base=cells[last_base].Char.UnicodeChar;
            if(base<0xd800||base>0xdfff) {
                WCHAR pair[2]={base,(WCHAR)cp},combined[4];
                if(FoldStringW(MAP_PRECOMPOSED,pair,2,combined,4)==1)
                    cells[last_base].Char.UnicodeChar=combined[0];
            }
        }
        return 0;
    }
    if(cx<0||cy<0||cx>=width||cy>=height)return -1;
    if(cp>0x10ffff||(cp>=0xd800&&cp<=0xdfff)||cp<32||(cp>=0x7f&&cp<0xa0))cp='?';
    pos=(size_t)cy*(size_t)width+(size_t)cx;last_base=pos;
    cells[pos].Attributes=attributes();
    if(cp>=0x10000) {
        if(cx+1>=width){cells[pos].Char.UnicodeChar=L'?';cx++;return 0;}
        cp-=0x10000;cells[pos].Char.UnicodeChar=(WCHAR)(0xd800+(cp>>10));
        cells[pos+1].Char.UnicodeChar=(WCHAR)(0xdc00+(cp&1023));cells[pos+1].Attributes=attributes();cx+=2;
    } else {
        cells[pos].Char.UnicodeChar=(WCHAR)cp;
        int n=le_display_width(cp);
        if(n==2&&cx+1<width) {
            cells[pos].Attributes|=COMMON_LVB_LEADING_BYTE;
            cells[pos+1].Char.UnicodeChar=L' ';cells[pos+1].Attributes=attributes()|COMMON_LVB_TRAILING_BYTE;
        }
        cx+=n>0?n:1;
    }
    return 0;
}
int conio_putwch(wchar_t value){return conio_putcp((uint32_t)value);}
int conio_getmouse(ConioMouseEvent *event) {
    if(!event)return -1;
    *event=latest_mouse_event;return 0;
}
static int mouse_value(const MOUSE_EVENT_RECORD *mouse) {
    CONSOLE_SCREEN_BUFFER_INFO info;
    if(mouse->dwEventFlags==MOUSE_MOVED||mouse->dwEventFlags==MOUSE_HWHEELED)return 0;
    if(!GetConsoleScreenBufferInfo(screen,&info))return 0;
    latest_mouse_event.x=mouse->dwMousePosition.X-info.srWindow.Left+1;
    latest_mouse_event.y=mouse->dwMousePosition.Y-info.srWindow.Top+1;
    latest_mouse_event.clicks=mouse->dwEventFlags==DOUBLE_CLICK?2:1;
    latest_mouse_event.released=0;
    if(mouse->dwEventFlags==MOUSE_WHEELED) {
        SHORT delta=(SHORT)HIWORD(mouse->dwButtonState);
        if(!delta)return 0;
        latest_mouse_event.button=delta>0?4:5;return 1;
    }
    DWORD buttons=mouse->dwButtonState&0xffffu;
    DWORD active=buttons?buttons:last_buttons;
    latest_mouse_event.released=buttons==0;last_buttons=buttons;
    if(active&FROM_LEFT_1ST_BUTTON_PRESSED)latest_mouse_event.button=1;
    else if(active&FROM_LEFT_2ND_BUTTON_PRESSED)latest_mouse_event.button=2;
    else if(active&RIGHTMOST_BUTTON_PRESSED)latest_mouse_event.button=3;
    else return 0;
    return 1;
}
static int key_value(const KEY_EVENT_RECORD *key) {
    switch(key->wVirtualKeyCode) {
        case VK_UP:return CONIO_KEY_UP;case VK_DOWN:return CONIO_KEY_DOWN;
        case VK_LEFT:return CONIO_KEY_LEFT;case VK_RIGHT:return CONIO_KEY_RIGHT;
        case VK_HOME:return CONIO_KEY_HOME;case VK_END:return CONIO_KEY_END;
        case VK_PRIOR:return CONIO_KEY_PAGEUP;case VK_NEXT:return CONIO_KEY_PAGEDOWN;
        case VK_INSERT:return CONIO_KEY_INSERT;case VK_DELETE:return CONIO_KEY_DELETE;
        case VK_BACK:return 127;case VK_RETURN:return '\n';case VK_ESCAPE:return 27;
        case VK_TAB:return key->dwControlKeyState&SHIFT_PRESSED?CONIO_KEY_BACKTAB:'\t';
        default:break;
    }
    if(key->wVirtualKeyCode>=VK_F1&&key->wVirtualKeyCode<=VK_F12)return CONIO_KEY_F1+key->wVirtualKeyCode-VK_F1;
    WCHAR cp=key->uChar.UnicodeChar;
    if(cp>=0xd800&&cp<=0xdbff){pending_high=cp;return -1;}
    if(cp>=0xdc00&&cp<=0xdfff) {
        if(!pending_high)return 0xfffd;
        uint32_t result=0x10000+(((uint32_t)pending_high-0xd800)<<10)+(cp-0xdc00);pending_high=0;return (int)result;
    }
    pending_high=0;
    if(cp)return (int)cp;
    if((key->dwControlKeyState&(LEFT_CTRL_PRESSED|RIGHT_CTRL_PRESSED))&&key->wVirtualKeyCode>='A'&&key->wVirtualKeyCode<='Z')return key->wVirtualKeyCode-'A'+1;
    return -1;
}
int conio_getwch(void) {
    if(repeat_left){repeat_left--;return repeat_key;}
    for(;;) {
        INPUT_RECORD record;DWORD count;
        if(!ReadConsoleInputW(input_handle,&record,1,&count))return -1;
        if(record.EventType==WINDOW_BUFFER_SIZE_EVENT) {
            CONSOLE_SCREEN_BUFFER_INFO info;
            if(GetConsoleScreenBufferInfo(screen,&info)) {
                int w=info.srWindow.Right-info.srWindow.Left+1,h=info.srWindow.Bottom-info.srWindow.Top+1;
                if(w!=width||h!=height){if(resize_frame(w,h))return -1;return CONIO_KEY_RESIZE;}
            }
        } else if(record.EventType==MOUSE_EVENT) {
            if(mouse_value(&record.Event.MouseEvent))return CONIO_KEY_MOUSE;
        } else if(record.EventType==KEY_EVENT&&record.Event.KeyEvent.bKeyDown) {
            int key=key_value(&record.Event.KeyEvent);
            if(key>=0){repeat_key=key;repeat_left=(int)record.Event.KeyEvent.wRepeatCount-1;if(repeat_left<0)repeat_left=0;return key;}
        }
    }
}
#endif
