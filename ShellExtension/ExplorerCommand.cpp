#include <windows.h>
#include <shlobj.h>
#include <shlwapi.h>
#include <wrl.h>
#include <wrl/module.h>
#include <string>
#include <memory>
#include <algorithm>

using namespace Microsoft::WRL;

static HMODULE module;

struct Command {
    ULONG id;
    PCWSTR title;
    PCWSTR action;
    EXPCMDFLAGS flags = ECF_DEFAULT;
    bool folderOnly = false;
};

// The Windows 11 flyout skips untitled separators. Make the disabled line the
// widest label so it spans the text area. Classic menus honor ECF_ISSEPARATOR.
static constexpr WCHAR divider[] = L"───────────────────────────";

// The ID is part of the canonical GUID. Keep it stable when inserting or reordering commands.
static constexpr Command commands[] = {
    {0, L"Explorer Utils", nullptr, ECF_HASSUBCOMMANDS},
    {1, L"Rename · First word + creation time", L"CreatedFirst"},
    {2, L"Rename · Parent folder + creation time", L"CreatedParent"},
    {3, L"Rename · Creation timestamp", L"CreatedFull"},
    {4, divider, nullptr, ECF_ISSEPARATOR},
    {5, L"Rename · First word + modified time", L"ModifiedFirst"},
    {6, L"Rename · Parent folder + modified time", L"ModifiedParent"},
    {7, L"Rename · Modified timestamp", L"ModifiedFull"},
    {8, divider, nullptr, ECF_ISSEPARATOR},
    {13, L"Remove · Old duplicates by creation time", L"RemoveOldCreated", ECF_DEFAULT, true},
    {14, L"Remove · New duplicates by creation time", L"RemoveNewCreated", ECF_DEFAULT, true},
    {15, divider, nullptr, ECF_ISSEPARATOR, true},
    {16, L"Remove · Old duplicates by modified time", L"RemoveOldModified", ECF_DEFAULT, true},
    {17, L"Remove · New duplicates by modified time", L"RemoveNewModified", ECF_DEFAULT, true},
    {18, divider, nullptr, ECF_ISSEPARATOR, true},
    {9, L"Move files to current folder", L"Move", ECF_DEFAULT, true},
    {10, L"Remove empty subdirectories", L"Clean", ECF_DEFAULT, true},
    {19, L"Normalize file extensions", L"NormalizeExtensions"},
    {11, divider, nullptr, ECF_ISSEPARATOR},
    {12, L"Undo last operation", L"Undo"},
};

static std::wstring executablePath() {
    std::wstring path(32768, L'\0');
    const DWORD length = GetModuleFileNameW(module, path.data(), static_cast<DWORD>(path.size()));
    if (!length || length >= path.size()) {
        return {};
    }
    path.resize(length);
    return path.substr(0, path.rfind(L'\\') + 1) + L"ExplorerUtils.exe";
}

static HRESULT addPath(IShellItem* item, std::wstring& arguments) {
    PWSTR raw = nullptr;
    HRESULT hr = item->GetDisplayName(SIGDN_FILESYSPATH, &raw);
    if (FAILED(hr)) {
        return hr;
    }
    std::unique_ptr<WCHAR, decltype(&CoTaskMemFree)> path(raw, CoTaskMemFree);
    if (!*raw || wcschr(raw, L'"')) {
        return E_INVALIDARG;
    }
    arguments += L" \"";
    arguments += raw;
    // A volume root ends in a backslash, which would escape the closing quote.
    if (arguments.back() == L'\\') {
        arguments += L'.';
    }
    arguments += L'"';
    return arguments.size() < 32767 ? S_OK : HRESULT_FROM_WIN32(ERROR_FILENAME_EXCED_RANGE);
}

static HRESULT addSelection(IShellItemArray* items, IUnknown* site, std::wstring& arguments) {
    DWORD count = 0;
    if (items && FAILED(items->GetCount(&count))) {
        return E_FAIL;
    }
    if (!count) {
        // Directory\Background has no selection. Resolve the folder from this Explorer tab.
        if (!site) {
            return E_FAIL;
        }
        ComPtr<IFolderView> view;
        ComPtr<IShellItem> folder;
        HRESULT hr = IUnknown_QueryService(site, SID_SFolderView, IID_PPV_ARGS(&view));
        if (SUCCEEDED(hr)) {
            hr = view->GetFolder(IID_PPV_ARGS(&folder));
        }
        return FAILED(hr) ? hr : addPath(folder.Get(), arguments);
    }
    for (DWORD i = 0; i < count; ++i) {
        ComPtr<IShellItem> item;
        HRESULT hr = items->GetItemAt(i, &item);
        if (SUCCEEDED(hr)) {
            hr = addPath(item.Get(), arguments);
        }
        if (FAILED(hr)) {
            return hr;
        }
    }
    return S_OK;
}

class __declspec(uuid("ce02517b-7de9-456f-bfe2-070b4bb2201a")) ExplorerCommand final
    : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IExplorerCommand, IObjectWithSite> {
    size_t index;
    ComPtr<IUnknown> site;

public:
    ExplorerCommand(size_t id = 0, IUnknown* source = nullptr) : index(id), site(source) {
    }

    IFACEMETHODIMP GetTitle(IShellItemArray*, PWSTR* title) override {
        return title ? SHStrDupW(commands[index].title, title) : E_POINTER;
    }

    IFACEMETHODIMP GetIcon(IShellItemArray*, PWSTR* icon) override try {
        if (!icon) {
            return E_POINTER;
        }
        *icon = nullptr;
        if (index) {
            return E_NOTIMPL;
        }
        const auto path = executablePath();
        return path.empty() ? E_FAIL : SHStrDupW((path + L",0").c_str(), icon);
    } catch (const std::bad_alloc&) {
        return E_OUTOFMEMORY;
    }

    IFACEMETHODIMP GetToolTip(IShellItemArray*, PWSTR* tip) override {
        if (!tip) {
            return E_POINTER;
        }
        *tip = nullptr;
        return E_NOTIMPL;
    }

    IFACEMETHODIMP GetCanonicalName(GUID* name) override {
        if (!name) {
            return E_POINTER;
        }
        *name = __uuidof(ExplorerCommand);
        name->Data1 += commands[index].id;
        return S_OK;
    }

    IFACEMETHODIMP GetState(IShellItemArray* items, BOOL, EXPCMDSTATE* state) override {
        if (!state) {
            return E_POINTER;
        }
        *state = ECS_HIDDEN;
        DWORD count = 0;
        if (items && FAILED(items->GetCount(&count))) {
            return E_FAIL;
        }
        if (count) {
            const bool folderOnly = commands[index].folderOnly;
            if (folderOnly && count != 1) {
                return S_OK;
            }
            // Explorer also marks browsable files such as ZIP archives as folders.
            const SFGAOF mask = folderOnly ? SFGAO_FILESYSTEM | SFGAO_FOLDER | SFGAO_STREAM : SFGAO_FILESYSTEM;
            SFGAOF attributes = 0;
            HRESULT hr = items->GetAttributes(SIATTRIBFLAGS_AND, mask, &attributes);
            if (FAILED(hr) || !(attributes & SFGAO_FILESYSTEM)) {
                return S_OK;
            }
            if (folderOnly && (!(attributes & SFGAO_FOLDER) || (attributes & SFGAO_STREAM))) {
                return S_OK;
            }
        }
        *state = (commands[index].flags & ECF_ISSEPARATOR) ? ECS_DISABLED : ECS_ENABLED;
        return S_OK;
    }

    IFACEMETHODIMP Invoke(IShellItemArray* items, IBindCtx*) override try {
        if (!commands[index].action) {
            return E_NOTIMPL;
        }
        const std::wstring exe = executablePath();
        if (exe.empty()) {
            return E_FAIL;
        }
        std::wstring arguments = L"\"" + exe + L"\" " + commands[index].action;
        HRESULT hr = S_OK;
        if (wcscmp(commands[index].action, L"Undo") != 0) {
            hr = addSelection(items, site.Get(), arguments);
        }
        if (SUCCEEDED(hr)) {
            STARTUPINFOW startup = {};
            startup.cb = sizeof(startup);
            PROCESS_INFORMATION process = {};
            if (CreateProcessW(
                exe.c_str(), arguments.data(), nullptr, nullptr, FALSE, 0, nullptr, nullptr, &startup, &process)) {
                CloseHandle(process.hThread);
                CloseHandle(process.hProcess);
                return S_OK;
            }
            hr = HRESULT_FROM_WIN32(GetLastError());
        }
        HWND owner = nullptr;
        if (site) {
            IUnknown_GetWindow(site.Get(), &owner);
        }
        MessageBoxW(owner,
            hr == HRESULT_FROM_WIN32(ERROR_FILENAME_EXCED_RANGE)
                ? L"The selection is too large. Select fewer files or use a folder instead."
                : L"Could not start Explorer Utils for this location.",
            L"Explorer Utils", MB_OK | MB_ICONERROR);
        return hr;
    } catch (const std::bad_alloc&) {
        return E_OUTOFMEMORY;
    }

    IFACEMETHODIMP GetFlags(EXPCMDFLAGS* flags) override {
        if (!flags) {
            return E_POINTER;
        }
        *flags = commands[index].flags;
        return S_OK;
    }

    IFACEMETHODIMP EnumSubCommands(IEnumExplorerCommand** result) override;

    IFACEMETHODIMP SetSite(IUnknown* source) override {
        site = source;
        return S_OK;
    }

    IFACEMETHODIMP GetSite(REFIID iid, void** result) override {
        if (!result) {
            return E_POINTER;
        }
        *result = nullptr;
        return site ? site->QueryInterface(iid, result) : E_FAIL;
    }
};

class CommandEnumerator final : public RuntimeClass<RuntimeClassFlags<ClassicCom>, IEnumExplorerCommand> {
    ComPtr<IUnknown> site;
    size_t next;

public:
    CommandEnumerator(IUnknown* source, size_t position = 1) : site(source), next(position) {
    }

    IFACEMETHODIMP Next(ULONG count, IExplorerCommand** results, ULONG* fetched) override {
        if (!results || (!fetched && count != 1)) {
            return E_POINTER;
        }
        ULONG written = 0;
        while (written < count && next < std::size(commands)) {
            auto command = Make<ExplorerCommand>(next, site.Get());
            if (!command) {
                while (written) {
                    results[--written]->Release();
                }
                return E_OUTOFMEMORY;
            }
            results[written++] = command.Detach();
            ++next;
        }
        if (fetched) {
            *fetched = written;
        }
        return written == count ? S_OK : S_FALSE;
    }

    IFACEMETHODIMP Skip(ULONG count) override {
        const size_t remaining = std::size(commands) - next;
        next += (std::min)(remaining, static_cast<size_t>(count));
        return count <= remaining ? S_OK : S_FALSE;
    }

    IFACEMETHODIMP Reset() override {
        next = 1;
        return S_OK;
    }

    IFACEMETHODIMP Clone(IEnumExplorerCommand** result) override {
        if (!result) {
            return E_POINTER;
        }
        *result = Make<CommandEnumerator>(site.Get(), next).Detach();
        return *result ? S_OK : E_OUTOFMEMORY;
    }
};

IFACEMETHODIMP ExplorerCommand::EnumSubCommands(IEnumExplorerCommand** result) {
    if (!result) {
        return E_POINTER;
    }
    *result = nullptr;
    if (index) {
        return E_NOTIMPL;
    }
    *result = Make<CommandEnumerator>(site.Get()).Detach();
    return *result ? S_OK : E_OUTOFMEMORY;
}

CoCreatableClass(ExplorerCommand);

BOOL WINAPI DllMain(HINSTANCE instance, DWORD reason, LPVOID) {
    if (reason == DLL_PROCESS_ATTACH) {
        module = instance;
    }
    return TRUE;
}

STDAPI DllGetClassObject(REFCLSID clsid, REFIID iid, void** result) {
    return Module<InProc>::GetModule().GetClassObject(clsid, iid, result);
}

STDAPI DllCanUnloadNow() {
    return Module<InProc>::GetModule().GetObjectCount() == 0 ? S_OK : S_FALSE;
}