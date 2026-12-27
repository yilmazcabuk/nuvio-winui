using System.Runtime.InteropServices;

namespace Nuvio.Media.Player;

// The subset of libmpv's client.h and render.h used by this adapter.
internal static unsafe partial class MpvNative
{
    private const string Library = "libmpv-2.dll";

    internal enum Format { String = 1, Flag = 3, Int64 = 4, Double = 5 }
    internal enum EventId { None, Shutdown, EndFile = 7, FileLoaded = 8, PropertyChange = 22 }
    internal enum Parameter { Api = 1, Size = 17, Format = 18, Stride = 19, Pixels = 20 }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Event
    {
        internal EventId Id;
        internal int Error;
        internal ulong UserData;
        internal void* Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct EndFile
    {
        internal int Reason;
        internal int Error;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct Property
    {
        internal byte* Name;
        internal Format Format;
        internal void* Data;
    }

    [StructLayout(LayoutKind.Sequential)]
    internal struct RenderParameter(Parameter kind, void* value)
    {
        internal Parameter Kind = kind;
        internal void* Value = value;
    }

    [LibraryImport(Library, EntryPoint = "mpv_create")]
    internal static partial nint Create();

    [LibraryImport(Library, EntryPoint = "mpv_initialize")]
    internal static partial int Initialize(nint player);

    [LibraryImport(Library, EntryPoint = "mpv_terminate_destroy")]
    internal static partial void TerminateDestroy(nint player);

    [LibraryImport(Library, EntryPoint = "mpv_error_string")]
    internal static partial nint ErrorString(int error);

    [LibraryImport(Library, EntryPoint = "mpv_set_option_string", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Option(nint player, string name, string value);

    [LibraryImport(Library, EntryPoint = "mpv_get_property_string", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial nint GetString(nint player, string name);

    [LibraryImport(Library, EntryPoint = "mpv_free")]
    internal static partial void Free(nint data);

    [LibraryImport(Library, EntryPoint = "mpv_observe_property", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int Observe(nint player, ulong id, string name, Format format);

    [LibraryImport(Library, EntryPoint = "mpv_set_property_async", StringMarshalling = StringMarshalling.Utf8)]
    internal static partial int SetAsync(nint player, ulong id, string name, Format format, void* value);

    [LibraryImport(Library, EntryPoint = "mpv_command_async")]
    internal static partial int CommandAsync(nint player, ulong id, byte** args);

    [LibraryImport(Library, EntryPoint = "mpv_wait_event")]
    internal static partial Event* WaitEvent(nint player, double timeout);

    [LibraryImport(Library, EntryPoint = "mpv_set_wakeup_callback")]
    internal static partial void SetWakeup(nint player, delegate* unmanaged<nint, void> callback, nint context);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_create")]
    internal static partial int CreateRenderer(out nint renderer, nint player, RenderParameter* parameters);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_set_update_callback")]
    internal static partial void SetUpdate(nint renderer, delegate* unmanaged<nint, void> callback, nint context);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_update")]
    internal static partial ulong Update(nint renderer);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_render")]
    internal static partial int Render(nint renderer, RenderParameter* parameters);

    [LibraryImport(Library, EntryPoint = "mpv_render_context_free")]
    internal static partial void FreeRenderer(nint renderer);
}
