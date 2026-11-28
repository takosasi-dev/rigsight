// 何枚かの画像を、繰り返し再生する GIF にまとめる。WPF の書き出しは繰り返しとコマの時間を書かないので、
// 書き出した後のバイト列に「繰り返し」のブロックと、コマごとの「表示時間」のブロックを差し込む。
using System.Windows.Media.Imaging;

namespace RigSight.Shots;

public static class GifWriter
{
    /// <param name="delayCs">1コマの表示時間(1/100 秒)。</param>
    public static void Save(IReadOnlyList<BitmapSource> frames, string path, int delayCs)
    {
        var encoder = new GifBitmapEncoder();
        foreach (var frame in frames)
        {
            encoder.Frames.Add(BitmapFrame.Create(frame));
        }
        using var raw = new MemoryStream();
        encoder.Save(raw);
        File.WriteAllBytes(path, Animate(raw.ToArray(), delayCs));
    }

    private static byte[] Animate(byte[] gif, int delayCs)
    {
        using var output = new MemoryStream(gif.Length + 1024);
        // ヘッダー(6)と画面の記述(7)、あれば全体の色の表
        var pos = 13;
        if ((gif[10] & 0x80) != 0)
        {
            pos += 3 * (1 << ((gif[10] & 0x07) + 1));
        }
        output.Write(gif, 0, pos);
        // 無限に繰り返す
        output.Write([0x21, 0xFF, 0x0B, .. "NETSCAPE2.0"u8, 0x03, 0x01, 0x00, 0x00, 0x00]);

        while (pos < gif.Length)
        {
            var block = gif[pos];
            if (block == 0x3B)
            {
                break;
            }
            if (block == 0x21)
            {
                // 拡張ブロック。元の表示時間のブロックは捨てて、ほかはそのまま写す
                var start = pos;
                var label = gif[pos + 1];
                pos += 2;
                pos = SkipSubBlocks(gif, pos);
                if (label != 0xF9)
                {
                    output.Write(gif, start, pos - start);
                }
            }
            else if (block == 0x2C)
            {
                // 画像の前に、表示時間のブロックを置く
                output.Write([0x21, 0xF9, 0x04, 0x00, (byte)(delayCs & 0xFF), (byte)(delayCs >> 8), 0x00, 0x00]);
                var start = pos;
                var flags = gif[pos + 9];
                pos += 10;
                if ((flags & 0x80) != 0)
                {
                    pos += 3 * (1 << ((flags & 0x07) + 1));
                }
                pos++; // LZW の最小の符号の長さ
                pos = SkipSubBlocks(gif, pos);
                output.Write(gif, start, pos - start);
            }
            else
            {
                throw new InvalidDataException($"GIF の知らないブロック 0x{block:X2}(位置 {pos})");
            }
        }
        output.WriteByte(0x3B);
        return output.ToArray();
    }

    private static int SkipSubBlocks(byte[] gif, int pos)
    {
        while (gif[pos] != 0)
        {
            pos += gif[pos] + 1;
        }
        return pos + 1;
    }
}
