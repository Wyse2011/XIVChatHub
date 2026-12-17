using System.IO;
using System.IO.Compression;
using System.Text;

namespace System.IO.Compression;

/// <summary>Small helpers to squeeze a theme into a short shareable code.</summary>
internal static class ZLibStreamHelper
{
    public static byte[] Compress(string text)
    {
        using var output = new MemoryStream();
        using (var z = new ZLibStream(output, CompressionLevel.SmallestSize))
        {
            var bytes = Encoding.UTF8.GetBytes(text);
            z.Write(bytes, 0, bytes.Length);
        }
        return output.ToArray();
    }

    public static string Decompress(byte[] data)
    {
        using var input = new MemoryStream(data);
        using var z = new ZLibStream(input, CompressionMode.Decompress);
        using var reader = new StreamReader(z, Encoding.UTF8);
        return reader.ReadToEnd();
    }
}
