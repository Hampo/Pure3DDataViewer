using NetP3DLib.P3D;
using Pure3DDataViewerPluginAPI.Enums;
using Pure3DDataViewerPluginAPI.Interfaces;

namespace Deduplicate.Handlers;
public class DeduplicateChunks : IFileHandler
{
    public string Name => "Remove Duplicate Chunks";

    public Image? Image => DeduplicatePlugin.DeduplicateImage;

    public IList<(string Name, bool Value)>? GetSettings() => null;

    public void SetSetting(string name, bool value)
    { }

    public FileCallbackResult Handle(P3DFile p3dFile)
    {
        var seenChunks = new HashSet<Chunk>(p3dFile.Chunks.Count, ChunkStructuralComparer.Instance);
        var dupeIndices = new List<int>(p3dFile.Chunks.Count);

        for (int i = 0; i < p3dFile.Chunks.Count; i++)
        {
            var chunk = p3dFile.Chunks[i];
            if (seenChunks.Contains(chunk))
                dupeIndices.Add(i);
            seenChunks.Add(chunk);
        }

        var removedCount = dupeIndices.Count;
        if (removedCount == 0)
        {
            MessageBox.Show("No duplicate chunks found.", Name, MessageBoxButtons.OK, MessageBoxIcon.Information);
            return FileCallbackResult.Unchanged;
        }

        if (MessageBox.Show($"Found {removedCount} duplicate chunk{(removedCount == 1 ? "" : "s")}.\nDo you want to remove {(removedCount == 1 ? "it" : "them")}?", Name, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
            return FileCallbackResult.Unchanged;

        p3dFile.Chunks.RemoveAtIndices(dupeIndices);
        return FileCallbackResult.Modified;
    }

    public bool IsFileSupported(P3DFile p3dFile) => true;

	private sealed class ChunkStructuralComparer : IEqualityComparer<Chunk>
	{
		public static ChunkStructuralComparer Instance { get; } = new();

		private ChunkStructuralComparer()
		{
		}

		public bool Equals(Chunk? x, Chunk? y)
		{
			if (ReferenceEquals(x, y))
				return true;

			if (x is null || y is null)
				return false;

			if (x.ID != y.ID)
				return false;

			var dataLength = x.DataLength;
			if (dataLength != y.DataLength)
				return false;

			var childCount = x.GetChildCount();
			if (childCount != y.Children.Count)
				return false;

			var dataBytes = x.DataBytes;
			var dataBytes2 = y.DataBytes;

			for (var i = 0; i < dataLength; i++)
				if (dataBytes[i] != dataBytes2[i])
					return false;

			for (var i = 0; i < childCount; i++)
				if (!Equals(x.Children[i], y.Children[i]))
					return false;

			return true;
		}

		public int GetHashCode(Chunk chunk)
		{
			ArgumentNullException.ThrowIfNull(chunk);

			var hash = new HashCode();

			hash.Add(chunk.ID);

			var dataLength = chunk.DataLength;
			hash.Add(dataLength);

			var dataBytes = chunk.DataBytes;

			for (var i = 0; i < dataLength; i++)
				hash.Add(dataBytes[i]);

			var childCount = chunk.GetChildCount();
			hash.Add(childCount);

			for (var i = 0; i < childCount; i++)
				hash.Add(GetHashCode(chunk.Children[i]));

			return hash.ToHashCode();
		}
	}
}
