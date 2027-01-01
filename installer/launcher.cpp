// HotkeysPro 安装启动器（原生，无 .NET 依赖）
//
// 自身结构（自解压）：
//     [launcher.exe][payload.zip][uint64 zipSize][char magic[4] = "HKPZ"]
// 运行流程：
//     1) 从自身尾部读出 zip 大小，把它释放到 %TEMP%\HotkeysPro_setup_xxxx\payload.zip
//     2) 调用系统自带 tar.exe 解包（Win10+ 都有 bsdtar，支持 zip）
//     3) 以管理员身份运行 install.ps1
//
// 选项：
//     --extract-only   只解包，弹框告诉路径（测试用）

#include <windows.h>
#include <shlobj.h>
#include <string>
#include <cstdio>

#pragma comment(lib, "shell32.lib")
#pragma comment(lib, "ole32.lib")

static void Msg(const std::wstring& text, UINT flags = MB_OK | MB_ICONINFORMATION)
{
    MessageBoxW(nullptr, text.c_str(), L"HotkeysPro 安装器", flags);
}

static std::wstring ExePath()
{
    wchar_t buf[MAX_PATH * 4];
    DWORD n = GetModuleFileNameW(nullptr, buf, (DWORD)(sizeof(buf) / sizeof(buf[0])));
    if (n == 0) return L"";
    return std::wstring(buf, n);
}

static std::wstring TempDir()
{
    wchar_t buf[MAX_PATH];
    DWORD n = GetTempPathW(MAX_PATH, buf);
    std::wstring t = (n > 0) ? std::wstring(buf, n) : L"C:\\Windows\\Temp\\";
    if (!t.empty() && t.back() == L'\\') t.pop_back();
    return t;
}

static std::wstring NewTempFolder()
{
    GUID g;
    CoCreateGuid(&g);
    wchar_t name[64];
    swprintf(name, 64, L"HotkeysPro_setup_%08x%04x", (unsigned)g.Data1, (unsigned)(g.Data2 & 0xFFFF));
    std::wstring dir = TempDir() + L"\\" + name;
    CreateDirectoryW(dir.c_str(), nullptr);
    return dir;
}

static bool ReadTail(HANDLE h, unsigned long long fileSize, unsigned long long& zipSize, bool& ok)
{
    ok = false;
    if (fileSize < 12 + 64) return false;
    LARGE_INTEGER pos;
    pos.QuadPart = (LONGLONG)(fileSize - 12);
    if (!SetFilePointerEx(h, pos, nullptr, FILE_BEGIN)) return false;
    unsigned char tail[12] = { 0 };
    DWORD got = 0;
    if (!ReadFile(h, tail, 12, &got, nullptr) || got != 12) return false;
    if (!(tail[8] == 'H' && tail[9] == 'K' && tail[10] == 'P' && tail[11] == 'Z')) return false;
    unsigned long long sz = 0;
    for (int i = 7; i >= 0; --i) sz = (sz << 8) | tail[i];
    if (sz == 0 || sz + 12 > fileSize) return false;
    zipSize = sz;
    ok = true;
    return true;
}

static bool DumpZip(const std::wstring& exe, unsigned long long fileSize, unsigned long long zipSize, const std::wstring& outPath)
{
    HANDLE in = CreateFileW(exe.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (in == INVALID_HANDLE_VALUE) return false;
    LARGE_INTEGER pos;
    pos.QuadPart = (LONGLONG)(fileSize - 12 - zipSize);
    bool ok = false;
    if (SetFilePointerEx(in, pos, nullptr, FILE_BEGIN))
    {
        HANDLE out = CreateFileW(outPath.c_str(), GENERIC_WRITE, 0, nullptr, CREATE_ALWAYS, 0, nullptr);
        if (out != INVALID_HANDLE_VALUE)
        {
            const DWORD BUF = 1 << 20;
            char* buf = new char[BUF];
            unsigned long long left = zipSize;
            ok = true;
            while (left > 0)
            {
                DWORD want = (DWORD)((left > BUF) ? BUF : left);
                DWORD got = 0;
                if (!ReadFile(in, buf, want, &got, nullptr) || got == 0) { ok = false; break; }
                DWORD wrote = 0;
                if (!WriteFile(out, buf, got, &wrote, nullptr) || wrote != got) { ok = false; break; }
                left -= got;
            }
            delete[] buf;
            CloseHandle(out);
        }
    }
    CloseHandle(in);
    return ok;
}

static bool RunWait(const std::wstring& cmdLine, const std::wstring& cwd)
{
    STARTUPINFOW si = { 0 };
    si.cb = sizeof(si);
    si.dwFlags = STARTF_USESHOWWINDOW;
    si.wShowWindow = SW_HIDE;
    PROCESS_INFORMATION pi = { 0 };
    std::wstring cl = cmdLine;
    if (!CreateProcessW(nullptr, (LPWSTR)cl.c_str(), nullptr, nullptr, FALSE,
                        CREATE_NO_WINDOW, nullptr, cwd.c_str(), &si, &pi))
        return false;
    WaitForSingleObject(pi.hProcess, 120000);
    DWORD code = 1;
    GetExitCodeProcess(pi.hProcess, &code);
    CloseHandle(pi.hThread);
    CloseHandle(pi.hProcess);
    return code == 0;
}

int wWinMain(HINSTANCE, HINSTANCE, LPWSTR lpCmdLine, int)
{
    CoInitialize(nullptr);
    bool extractOnly = (lpCmdLine && wcsstr(lpCmdLine, L"--extract-only") != nullptr);

    std::wstring exe = ExePath();
    std::wstring logPath = TempDir() + L"\\HotkeysPro-setup.log";
    FILE* lf = _wfopen(logPath.c_str(), L"a");
    auto LOG = [&](const std::wstring& m) {
        if (lf) { SYSTEMTIME st; GetLocalTime(&st); fwprintf(lf, L"%02d:%02d:%02d  %ls\n", st.wHour, st.wMinute, st.wSecond, m.c_str()); fflush(lf); }
    };

    LOG(L"=== 启动安装器 ===");

    HANDLE h = CreateFileW(exe.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h == INVALID_HANDLE_VALUE) { LOG(L"打不开自身"); Msg(L"安装包无法打开（可能被杀毒软件拦截）。", MB_ICONERROR); return 1; }
    LARGE_INTEGER li;
    GetFileSizeEx(h, &li);
    unsigned long long fileSize = (unsigned long long)li.QuadPart;
    CloseHandle(h);

    unsigned long long zipSize = 0;
    bool tailOk = false;
    HANDLE h2 = CreateFileW(exe.c_str(), GENERIC_READ, FILE_SHARE_READ, nullptr, OPEN_EXISTING, 0, nullptr);
    if (h2 != INVALID_HANDLE_VALUE) { ReadTail(h2, fileSize, zipSize, tailOk); CloseHandle(h2); }
    if (!tailOk) { LOG(L"载荷标记无效"); Msg(L"安装包不完整（可能下载被截断），请重新获取。", MB_ICONERROR); return 1; }

    std::wstring dir = NewTempFolder();
    std::wstring zip = dir + L"\\payload.zip";
    LOG(L"释放载荷 → " + zip);
    if (!DumpZip(exe, fileSize, zipSize, zip))
    {
        LOG(L"释放载荷失败");
        Msg(L"释放安装内容失败，请确认磁盘空间与杀毒软件设置。", MB_ICONERROR);
        return 1;
    }

    // 用系统自带 tar 解包（Windows 10 1803+ 自带 bsdtar，支持 zip）
    std::wstring tarCmd = L"tar.exe -xf \"" + zip + L"\" -C \"" + dir + L"\"";
    LOG(L"解包: " + tarCmd);
    if (!RunWait(tarCmd, dir))
    {
        // 退路：用 PowerShell 解包
        LOG(L"tar 失败，改用 PowerShell Expand-Archive");
        std::wstring ps = L"powershell.exe -NoProfile -ExecutionPolicy Bypass -Command \"Expand-Archive -Path '" + zip +
                          L"' -DestinationPath '" + dir + L"' -Force\"";
        RunWait(ps, dir);
    }
    DeleteFileW(zip.c_str());

    std::wstring ps1 = dir + L"\\install.ps1";
    if (GetFileAttributesW(ps1.c_str()) == INVALID_FILE_ATTRIBUTES)
    {
        LOG(L"解包后缺少 install.ps1");
        Msg(L"解包失败：没有找到 install.ps1。\n位置：" + dir, MB_ICONERROR);
        return 1;
    }
    LOG(L"解包完成: " + dir);

    if (extractOnly)
    {
        LOG(L"仅解包模式，退出");
        Msg(L"已解包到：\n" + dir);
        return 0;
    }

    // 以管理员身份运行安装脚本
    std::wstring args = L"-NoProfile -ExecutionPolicy Bypass -File \"" + ps1 + L"\"";
    HINSTANCE r = ShellExecuteW(nullptr, L"runas", L"powershell.exe", args.c_str(), dir.c_str(), SW_SHOWNORMAL);
    if ((INT_PTR)r <= 32)
    {
        LOG(L"提权失败: " + std::to_wstring((INT_PTR)r));
        Msg(L"需要管理员权限才能安装（Equalizer APO 要装到 Program Files）。\n\n"
            L"请右键本安装包 → 以管理员身份运行。", MB_ICONWARNING);
        return 1;
    }
    LOG(L"已启动安装脚本");
    return 0;
}
