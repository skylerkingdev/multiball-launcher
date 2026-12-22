using System.Buffers.Binary;
using Multiball.Platform;

namespace Multiball.Tests;

public class SoundsTests
{
    [Fact]
    public void The_picture_sounds_are_whole_wav_files_that_can_be_heard_and_do_not_clip()
    {
        foreach (var wav in new[] { Sounds.ShutterWav(), Sounds.NothingWav() })
        {
            Assert.Equal("RIFF"u8.ToArray(), wav[..4]);
            Assert.Equal(wav.Length - 8, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(4)));
            Assert.Equal(wav.Length - 44, BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40)));
            int peak = Enumerable.Range(0, (wav.Length - 44) / 2).Max(i => Math.Abs((int)BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(44 + i * 2))));
            Assert.InRange(peak, 8000, 32766);
        }
    }
}