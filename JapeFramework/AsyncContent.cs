using Microsoft.Xna.Framework.Content;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.Xna.Framework.Graphics;
using System.IO;
using BracketHouse.FontExtension;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Audio;
using Microsoft.Xna.Framework.Media;
using Serilog;
using AsepriteDotNet.Aseprite;


namespace AsyncContent
{
  public class AsyncAsset<T>
  {
    public bool IsLoaded { get; set; } = false;
    public bool IsFailed { get; private set; } = false;
    public T Value;
    public string AssetPath = "";

    public Action<T> OnReloaded;

    private Stopwatch m_stopwatch;

    public void LoadingDone(T loadedAsset)
    {
      m_stopwatch.Stop();
      var elapsedMs = m_stopwatch.ElapsedMilliseconds;

      if (loadedAsset != null)
        Value = loadedAsset;

      IsFailed = loadedAsset == null;
      IsLoaded = true;

      // Log.Information($"Asset of type {typeof(T).Name} loaded in {elapsedMs} ms from path {AssetPath}");
    }

    //public static implicit operator AsyncAsset<T>(T someValue)
    //{
    //  return new AsyncAsset<T>(someValue);
    //}

    public AsyncAsset()
    {
      m_stopwatch = Stopwatch.StartNew();
    }

    public static implicit operator T(AsyncAsset<T> classInstance)
    {
      return classInstance.Value;
    }
  }

  public class AssetManager
  {
    private static ContentManager m_content;
    private static GraphicsDevice m_graphicsDevice;
    private static readonly List<Task> m_loadingTasks = [];
    private static readonly Dictionary<Task, string> m_taskNames = new();
    private static AssetsLoader m_assetsLoader;
    private static readonly List<FileSystemWatcher> m_fileWatchers = [];

    public static Texture2D DefaultTexture;


#if WEB
    private static readonly bool m_debug = false;
#else
    private static readonly bool m_debug = false;
#endif

    public static void Initialize(ContentManager content, GraphicsDevice graphicsDevice)
    {
      m_content = content;
      m_graphicsDevice = graphicsDevice;
      m_assetsLoader = new AssetsLoader(m_graphicsDevice, m_content);

      CreateDefaultTexture();
    }

    private static void CreateDefaultTexture()
    {
      DefaultTexture = new Texture2D(m_graphicsDevice, 1, 1);
      Color[] data = new Color[1 * 1];
      for (int i = 0; i < 1 * 1; i++) data[i] = Color.White;
      DefaultTexture.SetData(data);
    }

    // Draw code calls AssetManager.Load every frame, and each resolution costs up to three
    // filesystem checks and some garbage. Found paths are remembered; a path that was not
    // found is looked up again next time, so a file added later is still picked up.
    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string> s_resolvedContentPaths = new();

    private static string GetContentPath(string path)
    {
      if (s_resolvedContentPaths.TryGetValue(path, out var resolved))
        return resolved;
      var found = ResolveContentPath(path);
      if (found != null)
        s_resolvedContentPaths[path] = found;
      return found ?? path;
    }

    private static string? ResolveContentPath(string path)
    {
      if (Path.Exists(path))
        return path;

      var newPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, path);
      if (File.Exists(newPath))
      {
        return newPath;
      }

      newPath = Path.Combine(m_content.RootDirectory, path);
      if (File.Exists(newPath))
      {
        return newPath;
      }

      var filename = Path.GetFileName(path);
      var dir = Path.GetDirectoryName(path);
      var contentRoot = m_content.RootDirectory;
      string currentDir = Environment.CurrentDirectory;

      var p = Path.Combine(currentDir, contentRoot, dir);

      if (!Path.Exists(p))
      {
        return null;
      }

      var files = Directory.GetFiles(p);
      foreach (var file in files)
      {
        var fileWithoutExtension = Path.GetFileNameWithoutExtension(file);
        if (fileWithoutExtension == filename)
        {
          return file;
        }
      }

      return null;
    }

    public static Stream GetFileStream(string path)
    {
      path = GetContentPath(path);

      return JapeFramework.TitleFiles.OpenStream(path);
    }

    public static byte[] GetFileBytes(string path)
    {
      path = GetContentPath(path);

      return File.ReadAllBytes(path);
    }

    // Create a small sized default value of each asset type for quick loading while the real asset is loading in the background
    // Effect, Model, SoundEffect, Song, SpriteFont, Texture, Texture2D, and TextureCube
    private static T CreateSmallDefaultAsset<T>()
    {
      // return typeof(T) switch
      // {
      //   { } texType when texType == typeof(Texture2D) => (T)Activator.CreateInstance(typeof(T), [m_graphicsDevice, 1, 1]),
      //   //TODO: Effect -> save simple shader as byte array and use as fallback
      //   // { } texType when texType == typeof(Effect) => (T)Activator.CreateInstance(typeof(T), [m_graphicsDevice, new byte[10]]),
      //   { } texType when texType == typeof(Model) => (T)Activator.CreateInstance(typeof(T), [m_graphicsDevice, new List<ModelBone>(), new List<ModelMesh>()]),
      //   { } texType when texType == typeof(SoundEffect) => (T)Activator.CreateInstance(typeof(T), [Array.Empty<byte>(), 1, AudioChannels.Mono]),
      //
      //   { } texType when texType == typeof(Song) => (T)Activator.CreateInstance(typeof(T), []),
      //   { } texType when texType == typeof(SpriteFont) => (T)Activator.CreateInstance(typeof(T), []),
      //   { } texType when texType == typeof(Texture) => (T)Activator.CreateInstance(typeof(T), []),
      //   { } texType when texType == typeof(TextureCube) => (T)Activator.CreateInstance(typeof(T), []),
      //   _ => default
      // };
      //
      return default;
    }

    private static T? LoadAsset<T>(string asset, bool forceReload)
    {
      T loadedAsset = default;
      object? loadedAssetObj = null;

      switch (typeof(T))
      {
        case Type texType when texType == typeof(Texture2D):
          loadedAssetObj = m_assetsLoader.LoadTexture(asset, forceReload) ?? DefaultTexture;
          break;
        case Type spriteType when spriteType == typeof(AsepriteFile):
          loadedAssetObj = m_assetsLoader.LoadAsepriteFile(asset, forceReload);
          break;
        case Type effectType when effectType == typeof(Effect):
          loadedAssetObj = m_assetsLoader.LoadEffect(asset, forceReload);
          break;
        case Type fieldFontType when fieldFontType == typeof(FieldFont):
          loadedAssetObj = m_assetsLoader.LoadFieldFont(asset, forceReload);
          break;
        case Type songType when songType == typeof(Song):
          loadedAssetObj = m_assetsLoader.LoadSong(asset, forceReload);
          break;
        case Type soundType when soundType == typeof(SoundEffect):
          loadedAssetObj = m_assetsLoader.LoadSound(asset, forceReload);
          break;
        case Type textType when textType == typeof(string):
          loadedAssetObj = m_assetsLoader.LoadTextString(asset, forceReload);
          break;
      }

      //if (loadedAssetObj != null)
      //{
      //  loadedAsset = (T)Convert.ChangeType(loadedAssetObj, typeof(T));
      //}

      if (loadedAssetObj != null)
      {
        loadedAsset = (T)loadedAssetObj;
      }

      return loadedAsset;
    }

    private static void LoadAsset<T>(AsyncAsset<T> assetContainer, string asset, bool forceReload)
    {
      try
      {
        T loadedAsset = assetContainer.Value;
        object? loadedAssetObj = null;

        switch (typeof(T))
        {
          case Type texType when texType == typeof(Texture2D):
            loadedAssetObj = m_assetsLoader.LoadTexture(asset, forceReload) ?? DefaultTexture;
            break;
          case Type spriteType when spriteType == typeof(AsepriteFile):
            loadedAssetObj = m_assetsLoader.LoadAsepriteFile(asset, forceReload);
            break;
          case Type effectType when effectType == typeof(Effect):
            loadedAssetObj = m_assetsLoader.LoadEffect(asset, forceReload);
            break;
          case Type fieldFontType when fieldFontType == typeof(FieldFont):
            loadedAssetObj = m_assetsLoader.LoadFieldFont(asset, forceReload);
            break;
          case Type songType when songType == typeof(Song):
            loadedAssetObj = m_assetsLoader.LoadSong(asset, forceReload);
            break;
          case Type soundType when soundType == typeof(SoundEffect):
            loadedAssetObj = m_assetsLoader.LoadSound(asset, forceReload);
            break;
          case Type textType when textType == typeof(string):
            loadedAssetObj = m_assetsLoader.LoadTextString(asset, forceReload);
            break;
        }

        //if (loadedAssetObj != null)
        //{
        //  loadedAsset = (T)Convert.ChangeType(loadedAssetObj, typeof(T));
        //}

        if (loadedAssetObj != null)
        {
          loadedAsset = (T)loadedAssetObj;
        }

        assetContainer.LoadingDone(loadedAsset);

        if (assetContainer.IsFailed && loadedAsset == null)
        {
          assetContainer.Value = CreateSmallDefaultAsset<T>();
        }
      }
      catch (Exception e)
      {
        Log.Error(e.ToString());
      }
    }

    public static void FakeMinimumLoadingTime(int milliseconds = 2000)
    {
      var task = Task.Run(async () =>
          {
            await Task.Delay(milliseconds);
          }).ContinueWith(task => { m_loadingTasks.Remove(task); });
      m_loadingTasks.Add(task);
      // m_taskNames.Add(task, "FakeLoading");
    }

    public static event Action BatchLoaded;

    public static T? Load<T>(string asset)
    {
      asset = GetContentPath(asset);
      return LoadAsset<T>(asset, false);
    }

    public static void ReloadAsset<T>(AsyncAsset<T> asset)
    {
      asset.IsLoaded = false;

      LoadAsset(asset, "Content/" + asset.AssetPath, true);
      asset.OnReloaded?.Invoke(asset);
      // var task = Task.Factory.StartNew(() =>
      // {
      //   LoadAsset(asset, "Content/" + asset.AssetPath, true);
      // }).ContinueWith(_ => asset.OnReloaded?.Invoke(asset));
      //
      // m_loadingTasks.Add(task);
    }

    public static AsyncAsset<T> LoadAsync<T>(string asset, bool waitForTask = false, Action<T> callbackDone = null, Action<T> onReloaded = null)
    {
      var assetContainer = new AsyncAsset<T>
      {
        Value = CreateSmallDefaultAsset<T>(),
        AssetPath = asset,
        OnReloaded = onReloaded
      };

#if WEB
      asset = GetContentPath(asset);

      var basePath = Directory.GetCurrentDirectory();

      asset = Path.Combine(basePath, asset);
      LoadAsset(assetContainer, asset, false);

      return assetContainer;

#else

      var task = Task.Run(() =>
      {
        try
        {
          asset = GetContentPath(asset);

          if (m_debug)
          {
            var basePath = PathHelper.FindProjectDirectory();
            if (asset.Contains("JFContent"))
            {
              basePath = Path.Combine(PathHelper.FindSolutionDirectory(), "JapeFramework");
            }

             //TODO: Breakout watcher in handler class to handle multiple assets pointing to same file on disk
             // Or Dictionary for m_fileWatchers
             FileSystemWatcher watcher = new();
             watcher.Changed += (s, e) =>
             {
               if (assetContainer.IsLoaded == false)
                 return;
               assetContainer.IsLoaded = false;

               var task = Task.Factory.StartNew(() =>
               {
                 //Reload asset when changed
                 LoadAsset(assetContainer, asset, true);
               }).ContinueWith(_ => onReloaded?.Invoke(assetContainer));

               m_loadingTasks.Add(task);

               m_taskNames.Add(task, asset);
             };

             watcher.Path = Path.Combine(basePath, Path.GetDirectoryName(asset));
             watcher.Filter = Path.GetFileName(asset);
             watcher.IncludeSubdirectories = true;
             watcher.EnableRaisingEvents = true;


             m_fileWatchers.Add(watcher);



            asset = Path.Combine(basePath, asset);

            LoadAsset(assetContainer, asset, false);
          }
          else
          {
            Log.Debug("Loading Asset: " + asset);
            LoadAsset(assetContainer, asset, false);
          }
          //var basePath = PathHelper.FindProjectDirectory();
          ////var cur = Directory.GetCurrentDirectory();

          //if (asset.Contains("JFContent"))
          //{
          //  basePath = Path.Combine(PathHelper.FindSolutionDirectory(), "JapeFramework");
          //}

          try
          {
            //if (m_debug)
            //{
            //  //TODO: Breakout watcher in handler class to handle multiple assets pointing to same file on disk
            //  // Or Dictionary for m_fileWatchers
            //  FileSystemWatcher watcher = new();
            //  watcher.Changed += (s, e) =>
            //  {
            //    if (assetContainer.IsLoaded == false)
            //      return;
            //    assetContainer.IsLoaded = false;

            //    var task = Task.Factory.StartNew(() =>
            //    {
            //      //Reload asset when changed
            //      LoadAsset(assetContainer, asset, true);
            //    }).ContinueWith(_ => onReloaded?.Invoke(assetContainer));

            //    m_loadingTasks.Add(task);

            //    m_taskNames.Add(task, asset);
            //  };

            //  watcher.Path = Path.Combine(basePath, Path.GetDirectoryName(asset));
            //  watcher.Filter = Path.GetFileName(asset);
            //  watcher.IncludeSubdirectories = true;
            //  watcher.EnableRaisingEvents = true;


            //  m_fileWatchers.Add(watcher);
            //}

            //asset = Path.Combine(basePath, asset);
          }
          catch (Exception ex)
          {
            Log.Warning("Could not add watcher: " + ex.Message);
          }

        }
        catch (Exception ex)
        {
          Log.Warning("Could not load asset: " + ex.Message);
        }
      }).ContinueWith(task =>
      {
        m_loadingTasks.Remove(task);
        callbackDone?.Invoke(assetContainer);
      });

      m_loadingTasks.Add(task);
      m_taskNames.Add(task, asset);

      if (waitForTask)
      {
        task.Wait();
      }

      return assetContainer;
#endif
    }

    private static bool wasLoadingContent = false;

    public static bool IsLoadingContent()
    {
      bool isLoadingContent = false;

      // if (m_loadingTasks.Count == 0)
      //   isLoadingContent = false;

      isLoadingContent = m_loadingTasks.Any(t => t.Status != TaskStatus.RanToCompletion);

      if (!isLoadingContent && wasLoadingContent)
      {
        //Should we actually batch loading based on an object? like MainMenu for example
        BatchLoaded?.Invoke();
        BatchLoaded = null;
      }

      wasLoadingContent = isLoadingContent;
      return isLoadingContent;
    }

    public static string TaskFailed()
    {
      var failed = m_loadingTasks?.FirstOrDefault(t => t.Status == TaskStatus.Faulted);
      if (failed != null)
      {
        var s = failed.Exception?.ToString();
        return s;
      }
      return "";
    }

    public static string GetTaskName()
    {
      var firstRunning = m_loadingTasks?.FirstOrDefault(t => t.Status == TaskStatus.Running);
      if (firstRunning != null)
      {
        bool found = m_taskNames.TryGetValue(firstRunning, out var name);
        if (found && !string.IsNullOrEmpty(name))
        {
          return name;
        }
      }

      return "";
    }

    public static void WaitForAllLoadingTasks()
    {
      var t = Task.WhenAll(m_loadingTasks);
      // t.ConfigureAwait(false);
      t.Wait();
    }

    public static void Unload()
    {
      m_content.Unload();
    }
  }
}
