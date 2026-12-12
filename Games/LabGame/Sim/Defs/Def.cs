using System;
using System.Collections.Generic;

namespace LabGame.Sim;

/// <summary>
/// Base of every static definition. <see cref="Id"/> is assigned at registration in
/// registration order; host and clients run the same build, so ids match across the network.
/// <see cref="Key"/> is a stable, human-readable identifier for tools and tests.
/// </summary>
public abstract class Def
{
  public int Id { get; internal set; } = -1;
  public string Key { get; }
  public string Name { get; set; }

  protected Def(string key, string name)
  {
    Key = key;
    Name = name;
  }

  public override string ToString() => $"{GetType().Name}({Key}#{Id})";
}

/// <summary>A read-only (after startup) table of definitions, queried by id or key.</summary>
public sealed class DefTable<T> where T : Def
{
  private readonly List<T> items = new();
  private readonly Dictionary<string, T> byKey = new(StringComparer.Ordinal);

  public int Count => items.Count;
  public IReadOnlyList<T> All => items;

  /// <summary>The definition with this id; throws for an invalid id.</summary>
  public T this[int id] => items[id];

  /// <summary>The definition with this id, or null for an invalid id (safe for network input).</summary>
  public T? Get(int id) => (uint)id < (uint)items.Count ? items[id] : null;

  public T? Find(string key) => byKey.TryGetValue(key, out var def) ? def : null;

  public T Require(string key) => Find(key) ?? throw new KeyNotFoundException($"No {typeof(T).Name} '{key}'.");

  internal T Add(T def)
  {
    if (def.Id >= 0)
    {
      if ((uint)def.Id < (uint)items.Count && ReferenceEquals(items[def.Id], def)) return def;
      throw new InvalidOperationException($"{def} is already registered in another table.");
    }
    if (byKey.ContainsKey(def.Key)) throw new InvalidOperationException($"Duplicate {typeof(T).Name} key '{def.Key}'.");
    def.Id = items.Count;
    items.Add(def);
    byKey[def.Key] = def;
    return def;
  }
}
