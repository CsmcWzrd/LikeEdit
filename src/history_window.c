#define _POSIX_C_SOURCE 200809L
#define _XOPEN_SOURCE 700
#include "history_window.h"
#include "platform.h"
#include <errno.h>
#include <stdarg.h>
#include <stdint.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>

static void gui_error(char *error,size_t cap,const char *format,...) {
    if(error && cap) {
        va_list args;va_start(args,format);vsnprintf(error,cap,format,args);va_end(args);
    }
}

#ifdef _WIN32
#ifndef _WIN32_WINNT
#define _WIN32_WINNT 0x0A00
#endif
#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <commctrl.h>
#include <wchar.h>

enum {ID_SEARCH=100,ID_FILES=101,ID_OPEN=102,ID_CLOSE=103,ID_FILTER_TIMER=1};
typedef struct {
    wchar_t *path;
    const wchar_t *name;
} NativeEntry;
typedef struct {
    HWND window,heading,description,search_label,search,files,status,open,close;
    NativeEntry *entries;
    size_t count,*visible,visible_count,selected;
    int done,accepted,failed;
    HFONT font;
    int owns_font;
} NativeHistory;

static int contains_case_insensitive(const wchar_t *text,const wchar_t *query) {
    if(!*query)return 1;
    return FindNLSStringEx(LOCALE_NAME_INVARIANT,FIND_FROMSTART|NORM_IGNORECASE,
                          text,-1,query,-1,NULL,NULL,NULL,0)>=0;
}
static void native_filter(NativeHistory *state) {
    wchar_t query[1025],count_text[160];
    KillTimer(state->window,ID_FILTER_TIMER);
    GetWindowTextW(state->search,query,(int)(sizeof(query)/sizeof(*query)));
    state->visible_count=0;
    for(size_t i=0;i<state->count;i++)
        if(contains_case_insensitive(state->entries[i].path,query))
            state->visible[state->visible_count++]=i;
    SendMessageW(state->files,WM_SETREDRAW,FALSE,0);
    ListView_SetItemState(state->files,-1,0,LVIS_SELECTED|LVIS_FOCUSED);
    ListView_SetItemCountEx(state->files,(int)state->visible_count,LVSICF_NOSCROLL);
    if(state->visible_count) {
        ListView_SetItemState(state->files,0,LVIS_SELECTED|LVIS_FOCUSED,LVIS_SELECTED|LVIS_FOCUSED);
        ListView_EnsureVisible(state->files,0,FALSE);
    }
    SendMessageW(state->files,WM_SETREDRAW,TRUE,0);
    InvalidateRect(state->files,NULL,TRUE);
    EnableWindow(state->open,state->visible_count!=0);
    if(!state->count) wcscpy(count_text,L"No previously opened files.");
    else if(*query) swprintf(count_text,sizeof(count_text)/sizeof(*count_text),
        L"%llu of %llu files - most recent first",
        (unsigned long long)state->visible_count,(unsigned long long)state->count);
    else swprintf(count_text,sizeof(count_text)/sizeof(*count_text),
        L"%llu files - most recent first",(unsigned long long)state->count);
    SetWindowTextW(state->status,count_text);
}
static void native_cancel(NativeHistory *state) {
    state->accepted=0;state->done=1;
    if(IsWindow(state->window))DestroyWindow(state->window);
}
static int native_file_available(const wchar_t *path) {
    /* Follow the stored absolute path and inspect its final target, without
       reading contents. The editor repeats its own check after selection. */
    DWORD attributes=GetFileAttributesW(path);
    if(attributes==INVALID_FILE_ATTRIBUTES || (attributes&FILE_ATTRIBUTE_DIRECTORY))return 0;
    HANDLE file=CreateFileW(path,FILE_READ_ATTRIBUTES,
        FILE_SHARE_READ|FILE_SHARE_WRITE|FILE_SHARE_DELETE,NULL,OPEN_EXISTING,
        FILE_ATTRIBUTE_NORMAL,NULL);
    if(file==INVALID_HANDLE_VALUE)return 0;
    BY_HANDLE_FILE_INFORMATION info;
    int result=GetFileType(file)==FILE_TYPE_DISK && GetFileInformationByHandle(file,&info) &&
               !(info.dwFileAttributes&FILE_ATTRIBUTE_DIRECTORY);
    CloseHandle(file);return result;
}
static void native_choose(NativeHistory *state,int displayed_row) {
    if(state->done)return;
    if(displayed_row<0)displayed_row=ListView_GetNextItem(state->files,-1,LVNI_SELECTED);
    if(displayed_row<0 || (size_t)displayed_row>=state->visible_count)return;
    size_t index=state->visible[(size_t)displayed_row];
    if(index>=state->count)return;
    if(!native_file_available(state->entries[index].path)) {
        MessageBoxW(state->window,
            L"The selected file is missing, inaccessible, or no longer a regular file.\n"
             "Choose another file or close this window.",L"Unable to open file",MB_OK|MB_ICONWARNING);
        return;
    }
    state->selected=index;state->accepted=1;state->done=1;DestroyWindow(state->window);
}
static LRESULT CALLBACK native_child(HWND child,UINT message,WPARAM wparam,LPARAM lparam,
                                      UINT_PTR subclass_id,DWORD_PTR reference) {
    NativeHistory *state=(NativeHistory *)reference;
    if(message==WM_KEYDOWN && wparam==VK_ESCAPE) {native_cancel(state);return 0;}
    if(message==WM_KEYDOWN && wparam==VK_RETURN) {
        if(child==state->search)native_filter(state);
        native_choose(state,-1);return 0;
    }
    if(message==WM_NCDESTROY)RemoveWindowSubclass(child,native_child,subclass_id);
    return DefSubclassProc(child,message,wparam,lparam);
}
static void native_layout(NativeHistory *state,int width,int height) {
    if(width<320)width=320;if(height<220)height=220;
    MoveWindow(state->heading,16,12,width-32,24,TRUE);
    MoveWindow(state->description,16,38,width-32,22,TRUE);
    MoveWindow(state->search_label,16,70,54,22,TRUE);
    MoveWindow(state->search,74,66,width-90,28,TRUE);
    MoveWindow(state->files,16,106,width-32,height-166,TRUE);
    MoveWindow(state->status,16,height-44,width-310,28,TRUE);
    MoveWindow(state->open,width-280,height-46,166,30,TRUE);
    MoveWindow(state->close,width-104,height-46,88,30,TRUE);
    int path_width=width-278;if(path_width<380)path_width=380;
    ListView_SetColumnWidth(state->files,0,220);
    ListView_SetColumnWidth(state->files,1,path_width);
}
static HWND native_control(NativeHistory *state,const wchar_t *class_name,const wchar_t *text,
                           DWORD extended,DWORD style,int id,HINSTANCE instance) {
    HWND child=CreateWindowExW(extended,class_name,text,WS_CHILD|WS_VISIBLE|style,
        0,0,1,1,state->window,(HMENU)(INT_PTR)id,instance,NULL);
    if(child)SendMessageW(child,WM_SETFONT,(WPARAM)state->font,TRUE);
    return child;
}
static LRESULT CALLBACK native_proc(HWND window,UINT message,WPARAM wparam,LPARAM lparam) {
    NativeHistory *state=(NativeHistory *)GetWindowLongPtrW(window,GWLP_USERDATA);
    if(message==WM_NCCREATE) {
        const CREATESTRUCTW *creation=(const CREATESTRUCTW *)lparam;
        state=(NativeHistory *)creation->lpCreateParams;state->window=window;
        SetWindowLongPtrW(window,GWLP_USERDATA,(LONG_PTR)state);
    }
    if(!state)return DefWindowProcW(window,message,wparam,lparam);
    switch(message) {
    case WM_CREATE: {
        HINSTANCE instance=((const CREATESTRUCTW *)lparam)->hInstance;
        state->font=CreateFontW(-18,0,0,0,FW_NORMAL,FALSE,FALSE,FALSE,DEFAULT_CHARSET,
            OUT_DEFAULT_PRECIS,CLIP_DEFAULT_PRECIS,CLEARTYPE_QUALITY,DEFAULT_PITCH,L"Segoe UI");
        state->owns_font=state->font!=NULL;
        if(!state->font)state->font=(HFONT)GetStockObject(DEFAULT_GUI_FONT);
        state->heading=native_control(state,L"STATIC",L"Previously opened files",0,SS_LEFT,0,instance);
        state->description=native_control(state,L"STATIC",L"Double-click a file to open it in a new editor tab.",0,SS_LEFT,0,instance);
        state->search_label=native_control(state,L"STATIC",L"Search:",0,SS_LEFT,0,instance);
        state->search=native_control(state,L"EDIT",L"",WS_EX_CLIENTEDGE,WS_TABSTOP|ES_AUTOHSCROLL,ID_SEARCH,instance);
        state->files=native_control(state,WC_LISTVIEWW,L"",WS_EX_CLIENTEDGE,
            WS_TABSTOP|LVS_REPORT|LVS_SINGLESEL|LVS_SHOWSELALWAYS|LVS_OWNERDATA,ID_FILES,instance);
        state->status=native_control(state,L"STATIC",L"",0,SS_LEFT,0,instance);
        state->open=native_control(state,L"BUTTON",L"Open in New Tab",0,WS_TABSTOP|BS_DEFPUSHBUTTON,ID_OPEN,instance);
        state->close=native_control(state,L"BUTTON",L"Close",0,WS_TABSTOP|BS_PUSHBUTTON,ID_CLOSE,instance);
        if(!state->heading||!state->description||!state->search_label||!state->search||
           !state->files||!state->status||!state->open||!state->close) {state->failed=1;return -1;}
        SendMessageW(state->search,EM_SETLIMITTEXT,1024,0);
        SendMessageW(state->search,EM_SETCUEBANNER,FALSE,(LPARAM)L"Filter by file name or full path");
        SendMessageW(state->files,LVM_SETUNICODEFORMAT,TRUE,0);
        ListView_SetExtendedListViewStyle(state->files,LVS_EX_FULLROWSELECT|LVS_EX_DOUBLEBUFFER|LVS_EX_LABELTIP);
        LVCOLUMNW column;memset(&column,0,sizeof(column));
        column.mask=LVCF_TEXT|LVCF_WIDTH|LVCF_SUBITEM;column.cx=220;column.pszText=L"File";
        if(SendMessageW(state->files,LVM_INSERTCOLUMNW,0,(LPARAM)&column)<0) {state->failed=1;return -1;}
        column.iSubItem=1;column.cx=800;column.pszText=L"Full path";
        if(SendMessageW(state->files,LVM_INSERTCOLUMNW,1,(LPARAM)&column)<0) {state->failed=1;return -1;}
        if(!SetWindowSubclass(state->search,native_child,1,(DWORD_PTR)state)||
           !SetWindowSubclass(state->files,native_child,1,(DWORD_PTR)state)) {state->failed=1;return -1;}
        native_filter(state);return 0;
    }
    case WM_SIZE:native_layout(state,(int)LOWORD(lparam),(int)HIWORD(lparam));return 0;
    case WM_GETMINMAXINFO: {
        MINMAXINFO *bounds=(MINMAXINFO *)lparam;
        bounds->ptMinTrackSize.x=640;bounds->ptMinTrackSize.y=360;return 0;
    }
    case WM_COMMAND:
        if(LOWORD(wparam)==ID_SEARCH && HIWORD(wparam)==EN_CHANGE)SetTimer(window,ID_FILTER_TIMER,100,NULL);
        else if(LOWORD(wparam)==ID_OPEN && HIWORD(wparam)==BN_CLICKED)native_choose(state,-1);
        else if(LOWORD(wparam)==ID_CLOSE && HIWORD(wparam)==BN_CLICKED)native_cancel(state);
        return 0;
    case WM_TIMER:if(wparam==ID_FILTER_TIMER)native_filter(state);return 0;
    case WM_NOTIFY: {
        const NMHDR *notification=(const NMHDR *)lparam;
        if(notification->hwndFrom!=state->files)break;
        if(notification->code==LVN_GETDISPINFOW) {
            NMLVDISPINFOW *display=(NMLVDISPINFOW *)lparam;
            if((display->item.mask&LVIF_TEXT) && display->item.iItem>=0 &&
               (size_t)display->item.iItem<state->visible_count) {
                size_t index=state->visible[(size_t)display->item.iItem];
                display->item.pszText=(wchar_t *)(display->item.iSubItem==0?
                    state->entries[index].name:state->entries[index].path);
            }
            return 0;
        }
        if(notification->code==NM_DBLCLK) {
            const NMITEMACTIVATE *activation=(const NMITEMACTIVATE *)lparam;
            if(activation->iItem>=0)native_choose(state,activation->iItem);
            return 0;
        }
        break;
    }
    case WM_CLOSE:native_cancel(state);return 0;
    case WM_DESTROY:state->done=1;return 0;
    default:break;
    }
    return DefWindowProcW(window,message,wparam,lparam);
}
static void native_free(NativeHistory *state) {
    for(size_t i=0;i<state->count;i++)free(state->entries[i].path);
    free(state->entries);free(state->visible);
    if(state->owns_font)DeleteObject(state->font);
}
int le_history_window(const LE_History *history,const char *exe_path,size_t *selected,
                      char *error,size_t error_size) {
    (void)exe_path;
    if(!history||!selected||history->count>LE_HISTORY_MAX_ENTRIES ||
       (history->count&&!history->entries)) {gui_error(error,error_size,"Invalid history snapshot");return -1;}
    *selected=SIZE_MAX;
    NativeHistory state;memset(&state,0,sizeof(state));
    state.entries=(NativeEntry *)calloc(history->count?history->count:1,sizeof(*state.entries));
    state.visible=(size_t *)calloc(history->count?history->count:1,sizeof(*state.visible));
    if(!state.entries||!state.visible) {native_free(&state);gui_error(error,error_size,"Out of memory");return -1;}
    size_t total=28;
    for(size_t i=0;i<history->count;i++) {
        const char *path=history->entries[i].path;size_t length=path?strlen(path):0;
        if(!length||length>LE_HISTORY_MAX_PATH_BYTES||length+12>LE_HISTORY_MAX_STORE_BYTES-total) {
            native_free(&state);gui_error(error,error_size,"Invalid or oversized history pathname");return -1;
        }
        int absolute=(length>=3 && path[1]==':' && (path[2]=='/'||path[2]=='\\')) ||
            (length>=2 && (path[0]=='/'||path[0]=='\\') && (path[1]=='/'||path[1]=='\\'));
        if(!absolute) {native_free(&state);gui_error(error,error_size,"History pathnames must be absolute");return -1;}
        total+=length+12;
        state.entries[i].path=le_path_wide(path);
        if(!state.entries[i].path) {native_free(&state);gui_error(error,error_size,"Invalid UTF-8 history pathname");return -1;}
        state.count++;
        const wchar_t *name=state.entries[i].path;
        for(const wchar_t *p=name;*p;p++)if(*p==L'/'||*p==L'\\')name=p+1;
        state.entries[i].name=name;
    }
    INITCOMMONCONTROLSEX controls={sizeof(controls),ICC_LISTVIEW_CLASSES};
    if(!InitCommonControlsEx(&controls)) {native_free(&state);gui_error(error,error_size,"Windows common controls unavailable");return -1;}
    HINSTANCE instance=GetModuleHandleW(NULL);WNDCLASSEXW klass;memset(&klass,0,sizeof(klass));klass.cbSize=sizeof(klass);
    const wchar_t *class_name=L"LikeEditHistoryWindow1";
    if(!GetClassInfoExW(instance,class_name,&klass)) {
        memset(&klass,0,sizeof(klass));klass.cbSize=sizeof(klass);klass.lpfnWndProc=native_proc;
        klass.hInstance=instance;klass.hCursor=LoadCursorW(NULL,MAKEINTRESOURCEW(32512));
        klass.hbrBackground=(HBRUSH)(COLOR_WINDOW+1);klass.lpszClassName=class_name;
        if(!RegisterClassExW(&klass)) {native_free(&state);gui_error(error,error_size,"Cannot register Windows history window");return -1;}
    }
    HWND window=CreateWindowExW(WS_EX_APPWINDOW|WS_EX_CONTROLPARENT,class_name,L"LikeEdit - File History",
        WS_OVERLAPPEDWINDOW|WS_CLIPCHILDREN,CW_USEDEFAULT,CW_USEDEFAULT,1080,680,
        NULL,NULL,instance,&state);
    if(!window) {native_free(&state);gui_error(error,error_size,"Cannot create Windows history window (error %lu)",(unsigned long)GetLastError());return -1;}
    ShowWindow(window,SW_SHOW);UpdateWindow(window);SetForegroundWindow(window);SetFocus(state.search);
    while(!state.done) {
        MSG event;int result=(int)GetMessageW(&event,NULL,0,0);
        if(result<=0) {if(result<0)state.failed=1;break;}
        /* Search/ListView Enter and Escape are handled by their subclasses;
           IsDialogMessage supplies conventional Tab navigation for buttons. */
        if(event.message==WM_KEYDOWN && event.wParam==VK_ESCAPE)native_cancel(&state);
        else if(event.message==WM_KEYDOWN && event.wParam==VK_RETURN &&
           (event.hwnd==state.search||event.hwnd==state.files)) {
            TranslateMessage(&event);DispatchMessageW(&event);
        } else if(event.message==WM_KEYDOWN && event.wParam==VK_RETURN &&
                  (event.hwnd==state.open||event.hwnd==state.close)) {
            SendMessageW(event.hwnd,BM_CLICK,0,0);
        } else if(!IsDialogMessageW(window,&event)) {TranslateMessage(&event);DispatchMessageW(&event);}
    }
    if(IsWindow(window))DestroyWindow(window);
    int result=state.failed?-1:state.accepted?1:0;
    if(result==1)*selected=state.selected;
    if(result<0)gui_error(error,error_size,"Windows history window failed");
    native_free(&state);return result;
}

#else /* POSIX/macOS: launch the packaged Python/Tk window without a shell. */
#include <fcntl.h>
#include <limits.h>
#include <poll.h>
#include <signal.h>
#include <sys/stat.h>
#include <sys/types.h>
#include <sys/wait.h>
#include <unistd.h>
#ifdef __APPLE__
#include <mach-o/dyld.h>
#endif

static char *join_path(const char *directory,const char *name) {
    size_t a=strlen(directory),b=strlen(name);
    if(a>SIZE_MAX-b-2)return NULL;
    char *path=(char *)malloc(a+b+2);if(!path)return NULL;
    memcpy(path,directory,a);if(a&&directory[a-1]!='/')path[a++]='/';
    memcpy(path+a,name,b+1);return path;
}
static char *absolute_regular(const char *path,int executable) {
    char *absolute=realpath(path,NULL);struct stat info;
    if(!absolute)return NULL;
    if(absolute[0]!='/'||stat(absolute,&info)||!S_ISREG(info.st_mode)||
       access(absolute,executable?X_OK:R_OK)) {free(absolute);return NULL;}
    return absolute;
}
static char *find_program(const char *name,int explicit_override) {
    if(!name||!*name)return NULL;
    if(strchr(name,'/')) {
        if(name[0]!='/'&&!explicit_override)return NULL;
        return absolute_regular(name,1);
    }
    const char *search=getenv("PATH");
    if(!search)search="/usr/local/bin:/usr/bin:/bin";
    const char *at=search;
    while(*at) {
        const char *end=strchr(at,':');size_t length=end?(size_t)(end-at):strlen(at);
        /* Empty and relative PATH elements search the CWD; exclude them. */
        if(length&&at[0]=='/') {
            char *directory=(char *)malloc(length+1);
            if(!directory)return NULL;
            memcpy(directory,at,length);directory[length]=0;
            char *candidate=join_path(directory,name);free(directory);
            char *found=candidate?absolute_regular(candidate,1):NULL;free(candidate);
            if(found)return found;
        }
        if(!end)break;
        at=end+1;
    }
    return NULL;
}
static char *running_executable(const char *exe_path) {
    char *result=NULL;
#ifdef __linux__
    char path[32769];ssize_t length=readlink("/proc/self/exe",path,sizeof(path)-1);
    if(length>0 && (size_t)length<sizeof(path)-1) {path[length]=0;result=absolute_regular(path,1);}
#elif defined(__APPLE__)
    uint32_t capacity=0;(void)_NSGetExecutablePath(NULL,&capacity);
    if(capacity&&capacity<=1024u*1024u) {
        char *path=(char *)malloc(capacity);
        if(path) {if(!_NSGetExecutablePath(path,&capacity))result=absolute_regular(path,1);free(path);}
    }
#endif
    if(!result && exe_path && *exe_path) {
        if(strchr(exe_path,'/'))result=absolute_regular(exe_path,1); /* Explicit argv path. */
        else result=find_program(exe_path,0);
    }
    return result;
}
static char *find_helper(const char *exe_path) {
    const char *override=getenv("LIKEEDIT_HISTORY_GUI_SCRIPT");
    if(override&&*override)return absolute_regular(override,0);
    char *executable=running_executable(exe_path),*result=NULL;
    if(executable) {
        char *separator=strrchr(executable,'/');
        if(separator) {if(separator==executable)separator[1]=0;else *separator=0;}
        const char *suffixes[]={"likeedit_history.py","../libexec/likeedit/history_window.py"};
        for(size_t i=0;i<sizeof(suffixes)/sizeof(*suffixes)&&!result;i++) {
            char *candidate=join_path(executable,suffixes[i]);
            if(candidate) {result=absolute_regular(candidate,0);free(candidate);}
        }
        free(executable);
    }
#ifdef LIKEEDIT_HISTORY_HELPER
    if(!result && LIKEEDIT_HISTORY_HELPER[0]=='/')result=absolute_regular(LIKEEDIT_HISTORY_HELPER,0);
#endif
    return result;
}
static int private_snapshot(const LE_History *history,char **path,char *error,size_t cap) {
    const char *directory=getenv("TMPDIR");if(!directory||directory[0]!='/')directory="/tmp";
    char *temporary=join_path(directory,"likeedit-history-XXXXXX");
    if(!temporary) {gui_error(error,cap,"Out of memory");return -1;}
    int fd=mkstemp(temporary);
    if(fd<0) {gui_error(error,cap,"Cannot create private history snapshot: %s",strerror(errno));free(temporary);return -1;}
    if(fchmod(fd,S_IRUSR|S_IWUSR)||fcntl(fd,F_SETFD,FD_CLOEXEC)) {
        gui_error(error,cap,"Cannot protect history snapshot: %s",strerror(errno));
        close(fd);unlink(temporary);free(temporary);return -1;
    }
    FILE *stream=fdopen(fd,"wb");
    if(!stream) {gui_error(error,cap,"Cannot write history snapshot: %s",strerror(errno));close(fd);unlink(temporary);free(temporary);return -1;}
    int failed=le_history_write_snapshot(stream,history,error,cap)!=0;
    if(fflush(stream)) {failed=1;gui_error(error,cap,"Cannot flush history snapshot: %s",strerror(errno));}
    if(fclose(stream)) {failed=1;gui_error(error,cap,"Cannot close history snapshot: %s",strerror(errno));}
    if(failed) {unlink(temporary);free(temporary);return -1;}
    *path=temporary;return 0;
}
static int make_pipe(int handles[2]) {
    if(pipe(handles))return -1;
    for(int i=0;i<2;i++) {
        if(handles[i]<3) {
            int replacement=fcntl(handles[i],F_DUPFD,3);
            if(replacement<0) {close(handles[0]);close(handles[1]);return -1;}
            close(handles[i]);handles[i]=replacement;
        }
        if(fcntl(handles[i],F_SETFD,FD_CLOEXEC)) {close(handles[0]);close(handles[1]);return -1;}
    }
    return 0;
}
static int run_helper(const char *python,const char *script,const char *snapshot,
                      size_t count,size_t *selected,char *error,size_t cap) {
    int output[2],diagnostic[2];
    if(make_pipe(output)) {gui_error(error,cap,"Cannot create GUI response pipe: %s",strerror(errno));return -1;}
    if(make_pipe(diagnostic)) {gui_error(error,cap,"Cannot create GUI diagnostic pipe: %s",strerror(errno));close(output[0]);close(output[1]);return -1;}
    pid_t child=fork();
    if(child<0) {
        gui_error(error,cap,"Cannot start history GUI: %s",strerror(errno));
        close(output[0]);close(output[1]);close(diagnostic[0]);close(diagnostic[1]);return -1;
    }
    if(child==0) {
        close(output[0]);close(diagnostic[0]);
        if(dup2(output[1],STDOUT_FILENO)<0||dup2(diagnostic[1],STDERR_FILENO)<0)_exit(127);
        close(output[1]);close(diagnostic[1]);
        int null_input=open("/dev/null",O_RDONLY);
        if(null_input>=0) {if(null_input!=STDIN_FILENO){(void)dup2(null_input,STDIN_FILENO);close(null_input);}}
        char *const arguments[]={(char *)python,"-I",(char *)script,(char *)snapshot,NULL};
        execv(python,arguments);
        const char failed[]="Cannot execute Python history helper";
        (void)write(STDERR_FILENO,failed,sizeof(failed)-1);_exit(127);
    }
    close(output[1]);close(diagnostic[1]);
    struct pollfd descriptors[2]={{output[0],POLLIN,0},{diagnostic[0],POLLIN,0}};
    unsigned char reply[4];size_t reply_size=0;int extra=0,remaining=2,failed=0;
    char detail[384]={0};size_t detail_size=0;
    while(remaining) {
        int ready=poll(descriptors,2,-1);
        if(ready<0) {if(errno==EINTR)continue;failed=1;break;}
        for(int i=0;i<2;i++)if(descriptors[i].fd>=0 && descriptors[i].revents) {
            unsigned char chunk[512];ssize_t length=read(descriptors[i].fd,chunk,sizeof(chunk));
            if(length<0&&errno==EINTR)continue;
            if(length<=0) {if(length<0)failed=1;close(descriptors[i].fd);descriptors[i].fd=-1;remaining--;continue;}
            if(i==0) {
                size_t copy=(size_t)length;
                if(copy>sizeof(reply)-reply_size) {copy=sizeof(reply)-reply_size;extra=1;}
                if(copy)memcpy(reply+reply_size,chunk,copy);
                reply_size+=copy;
            } else {
                for(ssize_t j=0;j<length&&detail_size+1<sizeof(detail);j++) {
                    unsigned char ch=chunk[j];detail[detail_size++]=(char)(ch<32||ch==127?' ':ch);
                }
                detail[detail_size]=0;
            }
        }
    }
    for(int i=0;i<2;i++)if(descriptors[i].fd>=0)close(descriptors[i].fd);
    if(failed)(void)kill(child,SIGTERM);
    int status=0;pid_t waited;
    do {waited=waitpid(child,&status,0);}while(waited<0&&errno==EINTR);
    if(failed||waited<0||!WIFEXITED(status)||WEXITSTATUS(status)!=0) {
        gui_error(error,cap,"History GUI unavailable: %s",detail_size?detail:"Python/Tk helper did not complete");return -1;
    }
    if(reply_size!=4||extra) {gui_error(error,cap,"History GUI returned an invalid selection response");return -1;}
    uint32_t index=(uint32_t)reply[0]|((uint32_t)reply[1]<<8)|((uint32_t)reply[2]<<16)|((uint32_t)reply[3]<<24);
    if(index==0)return 0;
    if((size_t)index>count) {gui_error(error,cap,"History GUI selection is outside the snapshot");return -1;}
    *selected=(size_t)index-1;return 1;
}
int le_history_window(const LE_History *history,const char *exe_path,size_t *selected,
                      char *error,size_t error_size) {
    if(!history||!selected||history->count>LE_HISTORY_MAX_ENTRIES||
       (history->count&&!history->entries)) {gui_error(error,error_size,"Invalid history snapshot");return -1;}
    *selected=SIZE_MAX;
    char *script=find_helper(exe_path);
    if(!script) {gui_error(error,error_size,"History GUI helper missing; install likeedit_history.py or set LIKEEDIT_HISTORY_GUI_SCRIPT");return -1;}
    const char *override=getenv("LIKEEDIT_HISTORY_GUI_PYTHON");
    char *python=find_program(override&&*override?override:"python3",override&&*override);
    if(!python) {free(script);gui_error(error,error_size,"History GUI needs Python 3 with Tk (or LIKEEDIT_HISTORY_GUI_PYTHON)");return -1;}
    char *snapshot=NULL;
    if(private_snapshot(history,&snapshot,error,error_size)) {free(script);free(python);return -1;}
    int result=run_helper(python,script,snapshot,history->count,selected,error,error_size);
    unlink(snapshot);free(snapshot);free(script);free(python);return result;
}
#endif
