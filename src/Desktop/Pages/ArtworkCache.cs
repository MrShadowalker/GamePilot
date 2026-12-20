namespace GamePilot;

// UI thread only. Limit retained decoded pixels, independent of the number of installed games.
sealed class ArtworkCache
{
    const long Budget = 48L * 1024 * 1024;
    sealed record Entry(string Key, BitmapImage Image, long Bytes);
    readonly LinkedList<Entry> recent = new();
    readonly Dictionary<string, LinkedListNode<Entry>> byId = [];
    long bytes;
    public bool TryGetValue(string key, out BitmapImage? image)
    {
        image = null;
        if (!byId.TryGetValue(key, out var node)) return false;
        recent.Remove(node);
        recent.AddFirst(node);
        image = node.Value.Image;
        return true;
    }
    public void Add(string key, BitmapImage image)
    {
        long size = (long)image.PixelWidth * image.PixelHeight * Math.Max(4,(image.Format.BitsPerPixel + 7)/8);
        if (size > Budget || byId.ContainsKey(key)) return;
        while (bytes + size > Budget || byId.Count >= 96)
        {
            var tail = recent.Last!.Value;
            byId.Remove(tail.Key);
            recent.RemoveLast();
            bytes -= tail.Bytes;
        }
        bytes += size;
        byId.Add(key,recent.AddFirst(new Entry(key,image,size)));
    }
}
