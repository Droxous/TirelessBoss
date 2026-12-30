using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace BossMod.UI;

// a short double beep with its own volume; the sounds of the game can be turned off or drowned out
public sealed partial class WarningSound : IDisposable
{
    private const int Rate = 44100;
    private const int HeaderSize = 44;

    private byte[]? _wave;
    private float _volume = -1;

    public void Play(float percent)
    {
        if (percent <= 0 || Service.IsMock)
            return;
        Stop(); // it plays straight from our memory, so it has to end before that changes
        if (_wave == null || _volume != percent)
        {
            var samples = Build(percent / 100);
            _wave = GC.AllocateUninitializedArray<byte>(samples.Length, true);
            samples.CopyTo(_wave, 0);
            _volume = percent;
        }
        PlaySound(Marshal.UnsafeAddrOfPinnedArrayElement(_wave, 0), 0, 0x0001 | 0x0002 | 0x0004); // in the background, no system beep if it fails, from memory
    }

    public void Dispose() => Stop();

    private void Stop()
    {
        if (_wave != null)
            PlaySound(0, 0, 0);
    }

    public static byte[] Build(float volume)
    {
        const float tone = 0.09f, pause = 0.05f;
        var count = (int)((2 * tone + pause) * Rate);
        var wave = new byte[HeaderSize + 2 * count];
        var span = wave.AsSpan();
        "RIFF"u8.CopyTo(span);
        BinaryPrimitives.WriteInt32LittleEndian(span[4..], wave.Length - 8);
        "WAVEfmt "u8.CopyTo(span[8..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[16..], 16);
        BinaryPrimitives.WriteInt16LittleEndian(span[20..], 1); // PCM
        BinaryPrimitives.WriteInt16LittleEndian(span[22..], 1); // one channel
        BinaryPrimitives.WriteInt32LittleEndian(span[24..], Rate);
        BinaryPrimitives.WriteInt32LittleEndian(span[28..], 2 * Rate);
        BinaryPrimitives.WriteInt16LittleEndian(span[32..], 2);
        BinaryPrimitives.WriteInt16LittleEndian(span[34..], 16);
        "data"u8.CopyTo(span[36..]);
        BinaryPrimitives.WriteInt32LittleEndian(span[40..], 2 * count);
        for (var i = 0; i < count; ++i)
        {
            var time = (float)i / Rate;
            var second = time >= tone + pause;
            var inTone = second ? time - tone - pause : time;
            if (inTone > tone)
                continue;
            // fading in and out avoids clicks
            var fade = Math.Clamp(Math.Min(inTone, tone - inTone) / 0.008f, 0, 1);
            var value = MathF.Sin(MathF.Tau * (second ? 1175 : 880) * inTone) * fade * Math.Clamp(volume, 0, 1) * 0.8f;
            BinaryPrimitives.WriteInt16LittleEndian(span[(HeaderSize + 2 * i)..], (short)(value * short.MaxValue));
        }
        return wave;
    }

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(nint sound, nint module, uint flags);
}
