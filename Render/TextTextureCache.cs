using System;
using System.Collections.Generic;
using System.Drawing;

namespace Taiqiuplus;

/// <summary>HUD 文字纹理缓存：同内容的文字只生成一次。</summary>
public sealed class TextTextureCache : IDisposable
{
    private const int MaxEntries = 128;

    private readonly IRenderer _renderer;
    private readonly Dictionary<string, Entry> _cache = new();

    public TextTextureCache(IRenderer renderer)
    {
        _renderer = renderer;
    }

    public readonly struct Entry
    {
        public Entry(int texture, int width, int height)
        {
            Texture = texture;
            Width = width;
            Height = height;
        }

        public int Texture { get; }
        public int Width { get; }
        public int Height { get; }
    }

    public Entry Get(string text, int pixelSize, bool bold, Color color)
    {
        pixelSize = Math.Clamp(pixelSize, 8, 96);
        string key = $"{pixelSize}|{(bold ? 1 : 0)}|{color.ToArgb()}|{text}";
        if (_cache.TryGetValue(key, out Entry entry)) return entry;

        if (_cache.Count >= MaxEntries) Clear();

        (byte[] data, int w, int h) = TextureFactory.TextTexture(text, pixelSize, bold, color);
        int texture = _renderer.CreateTexture(w, h, data, true);
        entry = new Entry(texture, w, h);
        _cache[key] = entry;
        return entry;
    }

    public void Clear()
    {
        foreach (Entry e in _cache.Values)
        {
            if (e.Texture != 0) _renderer.ReleaseTexture(e.Texture);
        }
        _cache.Clear();
    }

    public void Dispose() => Clear();
}