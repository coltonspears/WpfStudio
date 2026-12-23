using System.IO;
using System.Runtime.InteropServices;

namespace WpfStudio.PreviewHost.Demo;

/// <summary>
/// Writes frames and sound to an MP4 file (H.264 and AAC) with the encoders that come with Windows. Frames follow each
/// other at a fixed rate; the sound given with a frame is what is heard during it.
/// </summary>
internal sealed class Mp4Writer : IDisposable
{
    public const int SampleRate = 48000;
    private const long Second = 10_000_000;
    private readonly int _width, _height, _framesPerSecond;
    private readonly byte[] _planes;
    private readonly IMFSinkWriter _writer;
    private readonly int _video, _audio;
    private long _frames, _samples;
    private bool _completed;

    /// <param name="width">Even, as the encoder requires.</param>
    /// <param name="height">Even, as the encoder requires.</param>
    public Mp4Writer(string path, int width, int height, int framesPerSecond, bool sound)
    {
        if (width % 2 != 0 || height % 2 != 0 || width < 64 || height < 64) throw new ArgumentException("A video needs an even width and height of at least 64 pixels.");
        _width = width;
        _height = height;
        _framesPerSecond = framesPerSecond;
        _planes = new byte[width * height * 3 / 2];
        try { MediaFoundation.MFStartup(MediaFoundation.Version, 0); }
        catch (Exception exception) when (exception is DllNotFoundException or EntryPointNotFoundException)
        {
            throw new NotSupportedException("Windows Media Foundation, which encodes the video, is not installed. On an N edition of Windows add the Media Feature Pack; on Windows Server add the Media Foundation feature.", exception);
        }
        IMFSinkWriter? writer = null;
        try
        {
            MediaFoundation.MFCreateAttributes(out var attributes, 1);
            // Sound and picture are written in step already. Waiting for each other would only stall the thread the view lives on.
            attributes.SetUINT32(MediaFoundation.DisableThrottling, 1);
            MediaFoundation.MFCreateSinkWriterFromURL(path, IntPtr.Zero, attributes, out writer);
            writer.AddStream(VideoType(MediaFoundation.H264), out _video);
            writer.SetInputMediaType(_video, VideoType(MediaFoundation.Nv12), null);
            _audio = -1;
            if (sound)
            {
                writer.AddStream(AudioType(MediaFoundation.Aac), out _audio);
                writer.SetInputMediaType(_audio, AudioType(MediaFoundation.Pcm), null);
            }
            writer.BeginWriting();
            _writer = writer;
        }
        catch (Exception exception)
        {
            if (writer is not null) Marshal.ReleaseComObject(writer);
            _ = MediaFoundation.MFShutdown();
            if (exception is COMException or InvalidCastException) throw new NotSupportedException($"Windows could not start its H.264 encoder for a video of {width} by {height} pixels: {exception.Message}", exception);
            throw;
        }
    }

    /// <summary>How long the video is so far, in seconds.</summary>
    public double Seconds => (double)_frames / _framesPerSecond;
    /// <summary>The samples of sound that belong to the next frame.</summary>
    public int SamplesOfNextFrame => (int)((_frames + 1) * SampleRate / _framesPerSecond - _samples);

    private IMFMediaType VideoType(Guid format)
    {
        MediaFoundation.MFCreateMediaType(out var type);
        type.SetGUID(MediaFoundation.MajorType, MediaFoundation.Video);
        type.SetGUID(MediaFoundation.Subtype, format);
        type.SetUINT64(MediaFoundation.FrameSize, Pair(_width, _height));
        type.SetUINT64(MediaFoundation.FrameRate, Pair(_framesPerSecond, 1));
        type.SetUINT64(MediaFoundation.PixelAspectRatio, Pair(1, 1));
        type.SetUINT32(MediaFoundation.InterlaceMode, 2);
        type.SetUINT32(MediaFoundation.YuvMatrix, 1);
        type.SetUINT32(MediaFoundation.VideoPrimaries, 2);
        type.SetUINT32(MediaFoundation.TransferFunction, 5);
        type.SetUINT32(MediaFoundation.NominalRange, 2);
        if (format == MediaFoundation.H264)
        {
            // Text and thin lines need more than a film would: about a tenth of a bit per pixel, and never less than 2 Mbit/s.
            type.SetUINT32(MediaFoundation.AverageBitrate, (int)Math.Max(2_000_000, Math.Min(16_000_000L, (long)_width * _height * _framesPerSecond / 7)));
            type.SetUINT32(MediaFoundation.Mpeg2Profile, 100);
            type.SetUINT32(MediaFoundation.KeyframeSpacing, _framesPerSecond * 2);
        }
        return type;
    }

    private static IMFMediaType AudioType(Guid format)
    {
        MediaFoundation.MFCreateMediaType(out var type);
        type.SetGUID(MediaFoundation.MajorType, MediaFoundation.Audio);
        type.SetGUID(MediaFoundation.Subtype, format);
        type.SetUINT32(MediaFoundation.AudioBitsPerSample, 16);
        type.SetUINT32(MediaFoundation.AudioSamplesPerSecond, SampleRate);
        type.SetUINT32(MediaFoundation.AudioChannels, 1);
        if (format == MediaFoundation.Aac) type.SetUINT32(MediaFoundation.AudioBytesPerSecond, 16000);
        else
        {
            type.SetUINT32(MediaFoundation.AudioBlockAlignment, 2);
            type.SetUINT32(MediaFoundation.AudioBytesPerSecond, SampleRate * 2);
        }
        return type;
    }

    private static long Pair(int high, int low) => ((long)high << 32) | (uint)low;

    /// <param name="pixels">The picture as BGRA rows from the top, or null to show the last one again.</param>
    /// <param name="sound">The <see cref="SamplesOfNextFrame"/> samples heard during the frame; null is silence.</param>
    public void Write(byte[]? pixels, short[]? sound)
    {
        if (pixels is not null) ToNv12(pixels);
        int samples = SamplesOfNextFrame;
        long start = _frames * Second / _framesPerSecond, end = (_frames + 1) * Second / _framesPerSecond;
        Write(_video, _planes, _planes.Length, start, end - start);
        if (_audio >= 0)
        {
            var bytes = new byte[samples * 2];
            if (sound is not null) Buffer.BlockCopy(sound, 0, bytes, 0, Math.Min(bytes.Length, sound.Length * 2));
            Write(_audio, bytes, bytes.Length, _samples * Second / SampleRate, samples * Second / SampleRate);
        }
        _samples += samples;
        _frames++;
    }

    private void Write(int stream, byte[] data, int length, long time, long duration)
    {
        MediaFoundation.MFCreateMemoryBuffer(length, out var buffer);
        MediaFoundation.MFCreateSample(out var sample);
        try
        {
            buffer.Lock(out var memory, out _, out _);
            try { Marshal.Copy(data, 0, memory, length); }
            finally { buffer.Unlock(); }
            buffer.SetCurrentLength(length);
            sample.AddBuffer(buffer);
            sample.SetSampleTime(time);
            sample.SetSampleDuration(duration);
            _writer.WriteSample(stream, sample);
        }
        finally
        {
            Marshal.ReleaseComObject(sample);
            Marshal.ReleaseComObject(buffer);
        }
    }

    /// <summary>BGRA to a plane of brightness and a half-size plane of colour pairs, by the BT.709 matrix at video levels.</summary>
    private void ToNv12(byte[] pixels)
    {
        int width = _width, height = _height;
        byte[] planes = _planes;
        Parallel.For(0, height / 2, pair =>
        {
            int color = width * height + pair * width;
            for (int x = 0; x < width; x += 2)
            {
                int red = 0, green = 0, blue = 0;
                for (int corner = 0; corner < 4; corner++)
                {
                    int column = x + (corner & 1), row = pair * 2 + (corner >> 1), at = (row * width + column) * 4;
                    int b = pixels[at], g = pixels[at + 1], r = pixels[at + 2];
                    planes[row * width + column] = (byte)(16 + ((11966 * r + 40254 * g + 4064 * b + 32768) >> 16));
                    red += r;
                    green += g;
                    blue += b;
                }
                planes[color + x] = (byte)(128 + ((-6596 * red - 22189 * green + 28784 * blue + 131072) >> 18));
                planes[color + x + 1] = (byte)(128 + ((28784 * red - 26145 * green - 2639 * blue + 131072) >> 18));
            }
        });
    }

    /// <summary>Finishes the file. Without this it cannot be played.</summary>
    public void Complete()
    {
        if (_completed) return;
        _completed = true;
        _writer.Complete();
    }

    public void Dispose()
    {
        Marshal.ReleaseComObject(_writer);
        _ = MediaFoundation.MFShutdown();
    }

    /// <summary>Reads a WAV file of 16-bit samples as one channel at <see cref="SampleRate"/>.</summary>
    public static short[] ReadSound(string path)
    {
        byte[] bytes = File.ReadAllBytes(path);
        if (bytes.Length < 12 || BitConverter.ToUInt32(bytes, 0) != 0x46464952 || BitConverter.ToUInt32(bytes, 8) != 0x45564157) throw new InvalidDataException("The narration is not a WAV file.");
        int channels = 0, rate = 0, bits = 0;
        for (int at = 12; at + 8 <= bytes.Length;)
        {
            uint chunk = BitConverter.ToUInt32(bytes, at);
            int length = BitConverter.ToInt32(bytes, at + 4);
            at += 8;
            if (length < 0 || length > bytes.Length - at) length = bytes.Length - at;
            if (chunk == 0x20746d66 && length >= 16)
            {
                channels = BitConverter.ToInt16(bytes, at + 2);
                rate = BitConverter.ToInt32(bytes, at + 4);
                bits = BitConverter.ToInt16(bytes, at + 14);
            }
            else if (chunk == 0x61746164)
            {
                if (channels is < 1 or > 2 || bits != 16 || rate is < 8000 or > 192000) throw new InvalidDataException("The narration is not a WAV file of 16-bit samples.");
                int count = length / (2 * channels);
                var result = new short[(int)((long)count * SampleRate / rate)];
                for (int index = 0; index < result.Length; index++)
                {
                    double position = (double)index * rate / SampleRate;
                    int first = (int)position, second = Math.Min(first + 1, count - 1);
                    result[index] = (short)(Sample(first) + (Sample(second) - Sample(first)) * (position - first));
                }
                return result;

                double Sample(int index)
                {
                    int offset = at + index * 2 * channels;
                    return channels == 1 ? BitConverter.ToInt16(bytes, offset) : (BitConverter.ToInt16(bytes, offset) + BitConverter.ToInt16(bytes, offset + 2)) / 2d;
                }
            }
            at += length + (length & 1);
        }
        throw new InvalidDataException("The narration holds no sound.");
    }
}
