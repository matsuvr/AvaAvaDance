#define NOMINMAX
#include <windows.h>
#include <algorithm>

extern "C" __declspec(dllexport) bool ava_ui_bounds(HWND window,int* box,BOOL restore)
{
    if(!window || !box || IsIconic(window))return false;
    UINT dpi=GetDpiForWindow(window);
    if(!dpi)return false;
    if(!restore){
        RECT r{};if(!GetWindowRect(window,&r))return false;
        box[0]=r.left;box[1]=r.top;box[2]=MulDiv(r.right-r.left,96,dpi);box[3]=MulDiv(r.bottom-r.top,96,dpi);
        return true;
    }
    if(box[2]<220 || box[2]>8192 || box[3]<120 || box[3]>8192)return false;
    POINT pos{box[0],box[1]};HMONITOR monitor=MonitorFromPoint(pos,MONITOR_DEFAULTTONEAREST);
    MONITORINFO info{sizeof(info)};if(!GetMonitorInfo(monitor,&info))return false;
    RECT work=info.rcWork;int w=std::min<int>(MulDiv(box[2],dpi,96),work.right-work.left);
    int h=std::min<int>(MulDiv(box[3],dpi,96),work.bottom-work.top);
    int x=std::clamp<int>(box[0],work.left,work.right-w),y=std::clamp<int>(box[1],work.top,work.bottom-h);
    return SetWindowPos(window,nullptr,x,y,w,h,SWP_NOZORDER|SWP_NOACTIVATE)!=FALSE;
}
