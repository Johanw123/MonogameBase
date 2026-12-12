using System;
using System.Reflection;
using Microsoft.Xna.Framework.Graphics;

namespace LabGame.Client;

/// <summary>Which OpenGL renderer the game got (for stress reports: a software renderer changes what the numbers mean).</summary>
public static class GraphicsInfo
{
  private const int GlVendor = 0x1F00, GlRenderer = 0x1F01, GlVersion = 0x1F02;

  public static string Renderer(GraphicsDevice device)
  {
#if WEB
    return "WebGL (browser)";
#else
    try
    {
      // MonoGame keeps its GL bindings internal: ask them by reflection, read-only.
      var gl = typeof(GraphicsDevice).Assembly.GetType("MonoGame.OpenGL.GL");
      var getString = gl?.GetMethod("GetString", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
      if (getString == null) return "unknown";
      var nameType = getString.GetParameters()[0].ParameterType;
      string Ask(int name) => getString.Invoke(null, new[] { Enum.ToObject(nameType, name) }) as string ?? "?";
      return $"{Ask(GlRenderer)} / {Ask(GlVendor)} / {Ask(GlVersion)}";
    }
    catch (Exception e)
    {
      return $"unknown ({e.GetType().Name})";
    }
#endif
  }
}
