using System;
using System.IO;
using System.Runtime.InteropServices;

namespace LabGame.Client;

/// <summary>
/// System clipboard for room codes. Desktop: SDL2, which MonoGame DesktopGL has already
/// loaded. Browser: the page's clipboard API and its paste event (see wwwroot/index.html).
/// Both directions can fail quietly (no clipboard, permission refused); callers treat a
/// failed copy as "not copied" and a failed paste as nothing pasted.
/// </summary>
public static class Clipboard
{
  /// <summary>Puts text on the clipboard; false when that is not possible here.</summary>
  public static bool Copy(string text)
  {
#if WEB
    return Web.WebBootstrap.CopyText(text);
#else
    return Sdl.SetText(text);
#endif
  }

  /// <summary>Asks for the clipboard's text after Ctrl+V. Desktop answers at once; the browser
  /// answers through <see cref="TakePasted"/> a frame or more later (or not at all).</summary>
  public static void RequestPaste()
  {
#if WEB
    Web.WebBootstrap.RequestPaste();
#else
    pending = Sdl.GetText();
#endif
  }

  /// <summary>Text pasted since the last call, or null.</summary>
  public static string? TakePasted()
  {
#if WEB
    return Web.WebBootstrap.TakePasted();
#else
    string? text = pending;
    pending = null;
    return text;
#endif
  }

#if !WEB
  private static string? pending;

  /// <summary>SDL2's clipboard functions, looked up in the SDL library MonoGame loaded.</summary>
  private static class Sdl
  {
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetClipboardText();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetClipboardText(IntPtr text);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Free(IntPtr memory);

    private static bool loaded;
    private static GetClipboardText? get;
    private static SetClipboardText? set;
    private static Free? free;

    private static readonly string[] Names =
      ["libSDL2-2.0.so.0", "libSDL2-2.0.so", "libSDL2.so", "SDL2.dll", "libSDL2-2.0.0.dylib", "libSDL2.dylib"];

    private static bool Load()
    {
      if (loaded) return get != null;
      loaded = true;
      foreach (string name in Names)
      {
        if (!TryLoad(name, out var library)) continue;
        if (!NativeLibrary.TryGetExport(library, "SDL_GetClipboardText", out var g)
          || !NativeLibrary.TryGetExport(library, "SDL_SetClipboardText", out var s)
          || !NativeLibrary.TryGetExport(library, "SDL_free", out var f)) continue;
        get = Marshal.GetDelegateForFunctionPointer<GetClipboardText>(g);
        set = Marshal.GetDelegateForFunctionPointer<SetClipboardText>(s);
        free = Marshal.GetDelegateForFunctionPointer<Free>(f);
        return true;
      }
      return false;
    }

    private static bool TryLoad(string name, out IntPtr library)
    {
      // MonoGame ships SDL next to the game (runtimes/<rid>/native); the system copy also works.
      string[] folders =
      [
        AppContext.BaseDirectory,
        Path.Combine(AppContext.BaseDirectory, "runtimes", RuntimeInformation.RuntimeIdentifier, "native"),
        Path.Combine(AppContext.BaseDirectory, "runtimes", OperatingSystem.IsWindows() ? "win-x64" : OperatingSystem.IsMacOS() ? "osx" : "linux-x64", "native"),
      ];
      foreach (string folder in folders)
        if (NativeLibrary.TryLoad(Path.Combine(folder, name), out library)) return true;
      return NativeLibrary.TryLoad(name, out library);
    }

    public static string? GetText()
    {
      if (!Load()) return null;
      var pointer = get!();
      if (pointer == IntPtr.Zero) return null;
      try
      {
        return Marshal.PtrToStringUTF8(pointer);
      }
      finally
      {
        free!(pointer);
      }
    }

    public static bool SetText(string text)
    {
      if (!Load()) return false;
      var pointer = Marshal.StringToCoTaskMemUTF8(text);
      try
      {
        return set!(pointer) == 0;
      }
      finally
      {
        Marshal.FreeCoTaskMem(pointer);
      }
    }
  }
#endif
}
