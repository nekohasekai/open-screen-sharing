#define WIN32_LEAN_AND_MEAN
#include <windows.h>
#include <dbghelp.h>
#include <psapi.h>
#include <stdio.h>
#include <werapi.h>

typedef struct {
    HANDLE log;
    HANDLE dump;
} CrashFiles;

__declspec(dllexport) HRESULT WINAPI OutOfProcessExceptionEventCallback(
    PVOID context, PWER_RUNTIME_EXCEPTION_INFORMATION info, BOOL *claimed,
    PWSTR eventName, PDWORD nameSize, PDWORD signatureCount) {
    *claimed = FALSE;
    CrashFiles files;
    if (!info->bIsFatal || !ReadProcessMemory(info->hProcess, context, &files, sizeof(files), NULL)) {
        return S_OK;
    }

    HANDLE log;
    HANDLE dump;
    DWORD thread = GetThreadId(info->hThread);
    EXCEPTION_RECORD *record = &info->exceptionRecord;
    if (DuplicateHandle(info->hProcess, files.log, GetCurrentProcess(), &log, 0, FALSE, DUPLICATE_SAME_ACCESS)) {
        char module[MAX_PATH] = "unknown";
        MEMORY_BASIC_INFORMATION memory = {0};
        if (VirtualQueryEx(info->hProcess, record->ExceptionAddress, &memory, sizeof(memory)) && memory.Type == MEM_IMAGE) {
            GetModuleBaseNameA(info->hProcess, (HMODULE)memory.AllocationBase, module, sizeof(module));
        }
        char text[512];
        int length = snprintf(text, sizeof(text),
            "Exception: 0x%08lX\nThread: %lu\nLocation: %s+0x%llX\n",
            record->ExceptionCode, thread, module,
            (unsigned long long)((uintptr_t)record->ExceptionAddress - (uintptr_t)memory.AllocationBase));
        if (record->ExceptionCode == STATUS_STACK_BUFFER_OVERRUN && record->NumberParameters > 0) {
            length += snprintf(text + length, sizeof(text) - length,
                "Fast fail code: %lu\n", (DWORD)record->ExceptionInformation[0]);
        }
        DWORD written;
        WriteFile(log, text, length, &written, NULL);
        CloseHandle(log);
    }
    if (DuplicateHandle(info->hProcess, files.dump, GetCurrentProcess(), &dump, 0, FALSE, DUPLICATE_SAME_ACCESS)) {
        EXCEPTION_POINTERS pointers = {record, &info->context};
        MINIDUMP_EXCEPTION_INFORMATION exception = {thread, &pointers, FALSE};
        if (!MiniDumpWriteDump(info->hProcess, GetProcessId(info->hProcess), dump,
                MiniDumpNormal, &exception, NULL, NULL)) {
            SetFilePointer(dump, 0, NULL, FILE_BEGIN);
            SetEndOfFile(dump);
        }
        CloseHandle(dump);
    }
    return S_OK;
}

__declspec(dllexport) HRESULT WINAPI OutOfProcessExceptionEventSignatureCallback(
    PVOID context, PWER_RUNTIME_EXCEPTION_INFORMATION info, DWORD index,
    PWSTR name, PDWORD nameSize, PWSTR value, PDWORD valueSize) {
    return E_NOTIMPL;
}

__declspec(dllexport) HRESULT WINAPI OutOfProcessExceptionEventDebuggerLaunchCallback(
    PVOID context, PWER_RUNTIME_EXCEPTION_INFORMATION info, PBOOL custom,
    PWSTR debugger, PDWORD size, PBOOL autoLaunch) {
    return E_NOTIMPL;
}
