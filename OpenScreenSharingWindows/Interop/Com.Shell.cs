using System.Runtime.InteropServices;
using System.Runtime.InteropServices.Marshalling;

namespace Io.Nekohasekai.ScreenSharing.Interop;

[GeneratedComInterface]
[Guid("92ca9dcd-5622-4bba-a805-5e9f541bd8c9")]
internal partial interface IObjectArray
{
    uint GetCount();

    nint GetAt(uint index, in Guid iid);
}

[GeneratedComInterface]
[Guid("5632b1a4-e38a-400a-928a-d4cd63230295")]
internal partial interface IObjectCollection : IObjectArray
{
    void AddObject(IShellLinkW item);
}

[GeneratedComInterface]
[Guid("6332debf-87b5-4670-90c0-5e57b408a49e")]
internal partial interface ICustomDestinationList
{
    void SetAppID([MarshalAs(UnmanagedType.LPWStr)] string appId);

    void BeginList(out uint minSlots, in Guid iid, out nint removedItems);

    void AppendCategory([MarshalAs(UnmanagedType.LPWStr)] string category, IObjectArray items);

    void AppendKnownCategory(int category);

    void AddUserTasks(IObjectArray tasks);

    void CommitList();
}

[GeneratedComInterface]
[Guid("000214f9-0000-0000-c000-000000000046")]
internal unsafe partial interface IShellLinkW
{
    void GetPath(char* file, int length, nint findData, uint flags);

    void GetIDList(out nint idList);

    void SetIDList(nint idList);

    void GetDescription(char* name, int length);

    void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string name);

    void GetWorkingDirectory(char* directory, int length);

    void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string directory);

    void GetArguments(char* arguments, int length);

    void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string arguments);

    void GetHotkey(out ushort hotkey);

    void SetHotkey(ushort hotkey);

    void GetShowCmd(out int showCommand);

    void SetShowCmd(int showCommand);

    void GetIconLocation(char* iconPath, int length, out int iconIndex);

    void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string iconPath, int iconIndex);

    void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string relativePath, uint reserved);

    void Resolve(nint window, uint flags);

    void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
}

[GeneratedComInterface]
[Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99")]
internal partial interface IPropertyStore
{
    uint GetCount();

    void GetAt(uint index, out PropertyKey key);

    void GetValue(in PropertyKey key, out PropVariant value);

    void SetValue(in PropertyKey key, in PropVariant value);

    void Commit();
}

[GeneratedComInterface]
[Guid("56fdf342-fd6d-11d0-958a-006097c9a090")]
internal partial interface ITaskbarList
{
    void HrInit();

    void AddTab(nint window);

    void DeleteTab(nint window);

    void ActivateTab(nint window);

    void SetActiveAlt(nint window);
}

[GeneratedComInterface]
[Guid("602d4995-b13a-429b-a66e-1935e44f4317")]
internal partial interface ITaskbarList2 : ITaskbarList
{
    void MarkFullscreenWindow(nint window, [MarshalAs(UnmanagedType.Bool)] bool fullScreen);
}

[GeneratedComInterface]
[Guid("46eb5926-582e-4017-9fdf-e8998daa0950")]
internal partial interface IImageList
{
    [PreserveSig]
    int Add(nint image, nint mask, out int index);

    [PreserveSig]
    int ReplaceIcon(int index, nint icon, out int replaced);

    [PreserveSig]
    int SetOverlayImage(int image, int overlay);

    [PreserveSig]
    int Replace(int index, nint image, nint mask);

    [PreserveSig]
    int AddMasked(nint image, uint maskColor, out int index);

    [PreserveSig]
    int Draw(nint parameters);

    [PreserveSig]
    int Remove(int index);

    [PreserveSig]
    int GetIcon(int index, uint flags, out nint icon);
}

[GeneratedComInterface]
[Guid("de5bf786-477a-11d2-839d-00c04fd918d0")]
internal unsafe partial interface IDragSourceHelper
{
    [PreserveSig]
    int InitializeFromBitmap(ShDragImage* image, nint dataObject);

    [PreserveSig]
    int InitializeFromWindow(nint window, NativePoint* point, nint dataObject);
}

[GeneratedComInterface]
[Guid("0000010e-0000-0000-c000-000000000046")]
internal unsafe partial interface IDataObject
{
    [PreserveSig]
    int GetData(FormatEtc* format, StgMedium* medium);

    [PreserveSig]
    int GetDataHere(FormatEtc* format, StgMedium* medium);

    [PreserveSig]
    int QueryGetData(FormatEtc* format);

    [PreserveSig]
    int GetCanonicalFormatEtc(FormatEtc* format, FormatEtc* result);

    [PreserveSig]
    int SetData(FormatEtc* format, StgMedium* medium, int release);

    [PreserveSig]
    int EnumFormatEtc(uint direction, nint* enumerator);

    [PreserveSig]
    int DAdvise(FormatEtc* format, uint flags, nint sink, uint* connection);

    [PreserveSig]
    int DUnadvise(uint connection);

    [PreserveSig]
    int EnumDAdvise(nint* enumerator);
}

[GeneratedComInterface]
[Guid("3d8b0590-f691-11d2-8ea9-006097df5bd4")]
internal unsafe partial interface IDataObjectAsyncCapability
{
    [PreserveSig]
    int SetAsyncMode(int async);

    [PreserveSig]
    int GetAsyncMode(int* async);

    [PreserveSig]
    int StartOperation(nint bindContext);

    [PreserveSig]
    int InOperation(int* inOperation);

    [PreserveSig]
    int EndOperation(int result, nint bindContext, uint effects);
}

[GeneratedComInterface]
[Guid("00000121-0000-0000-c000-000000000046")]
internal partial interface IDropSource
{
    [PreserveSig]
    int QueryContinueDrag(int escapePressed, uint keyState);

    [PreserveSig]
    int GiveFeedback(uint effect);
}
