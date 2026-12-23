using System.Runtime.InteropServices;

namespace WpfStudio.PreviewHost.Demo;

/// <summary>The part of Windows Media Foundation that writes an MP4 file. The members of an interface stand in the order of its vtable, called or not.</summary>
internal static class MediaFoundation
{
    internal const int Version = 0x00020070;

    internal static readonly Guid MajorType = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f");
    internal static readonly Guid Subtype = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5");
    internal static readonly Guid AverageBitrate = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e");
    internal static readonly Guid InterlaceMode = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd");
    internal static readonly Guid FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d");
    internal static readonly Guid FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0");
    internal static readonly Guid PixelAspectRatio = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6");
    internal static readonly Guid Mpeg2Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036");
    internal static readonly Guid KeyframeSpacing = new("c16eb52b-73a1-476f-8d62-839d6a020652");
    internal static readonly Guid YuvMatrix = new("3e23d450-2c75-4d25-a00e-b91670d12327");
    internal static readonly Guid VideoPrimaries = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935");
    internal static readonly Guid TransferFunction = new("5fb0fce9-be5c-4935-a811-ec838f8eed93");
    internal static readonly Guid NominalRange = new("c21b8ee5-b956-4071-8daf-325edf5cab11");
    internal static readonly Guid AudioChannels = new("37e48bf5-645e-4c5b-89de-ada9e29b696a");
    internal static readonly Guid AudioSamplesPerSecond = new("5faeeae7-0290-4c31-9e8a-c534f68d9dba");
    internal static readonly Guid AudioBitsPerSample = new("f2deb57f-40fa-4764-aa33-ed4f2d1ff669");
    internal static readonly Guid AudioBytesPerSecond = new("1aab75c8-cfef-451c-ab95-ac034b8e1731");
    internal static readonly Guid AudioBlockAlignment = new("322de230-9eeb-43bd-ab7a-ff412251541d");
    internal static readonly Guid DisableThrottling = new("08b845d8-2b74-4afe-9d53-be16d2d5ae4f");

    internal static readonly Guid Video = new("73646976-0000-0010-8000-00aa00389b71");
    internal static readonly Guid Audio = new("73647561-0000-0010-8000-00aa00389b71");
    internal static readonly Guid H264 = new("34363248-0000-0010-8000-00aa00389b71");
    internal static readonly Guid Nv12 = new("3231564e-0000-0010-8000-00aa00389b71");
    internal static readonly Guid Aac = new("00001610-0000-0010-8000-00aa00389b71");
    internal static readonly Guid Pcm = new("00000001-0000-0010-8000-00aa00389b71");

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    internal static extern void MFStartup(int version, int flags);

    [DllImport("mfplat.dll", ExactSpelling = true)]
    internal static extern int MFShutdown();

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    internal static extern void MFCreateAttributes(out IMFAttributes attributes, int initialSize);

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    internal static extern void MFCreateMediaType(out IMFMediaType type);

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    internal static extern void MFCreateSample(out IMFSample sample);

    [DllImport("mfplat.dll", ExactSpelling = true, PreserveSig = false)]
    internal static extern void MFCreateMemoryBuffer(int length, out IMFMediaBuffer buffer);

    [DllImport("mfreadwrite.dll", ExactSpelling = true, PreserveSig = false, CharSet = CharSet.Unicode)]
    internal static extern void MFCreateSinkWriterFromURL(string url, IntPtr byteStream, IMFAttributes attributes, out IMFSinkWriter writer);
}

[ComImport, Guid("2cd2d921-c447-44a7-a13c-4adabfc247e3"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFAttributes
{
    void GetItem();
    void GetItemType();
    void CompareItem();
    void Compare();
    void GetUINT32();
    void GetUINT64();
    void GetDouble();
    void GetGUID();
    void GetStringLength();
    void GetString();
    void GetAllocatedString();
    void GetBlobSize();
    void GetBlob();
    void GetAllocatedBlob();
    void GetUnknown();
    void SetItem();
    void DeleteItem();
    void DeleteAllItems();
    void SetUINT32(in Guid key, int value);
    void SetUINT64(in Guid key, long value);
    void SetDouble();
    void SetGUID(in Guid key, in Guid value);
    void SetString();
    void SetBlob();
    void SetUnknown();
    void LockStore();
    void UnlockStore();
    void GetCount();
    void GetItemByIndex();
    void CopyAllItems();
}

[ComImport, Guid("44ae0fa8-ea31-4109-8d2e-4cae4997c555"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaType
{
    void GetItem();
    void GetItemType();
    void CompareItem();
    void Compare();
    void GetUINT32();
    void GetUINT64();
    void GetDouble();
    void GetGUID();
    void GetStringLength();
    void GetString();
    void GetAllocatedString();
    void GetBlobSize();
    void GetBlob();
    void GetAllocatedBlob();
    void GetUnknown();
    void SetItem();
    void DeleteItem();
    void DeleteAllItems();
    void SetUINT32(in Guid key, int value);
    void SetUINT64(in Guid key, long value);
    void SetDouble();
    void SetGUID(in Guid key, in Guid value);
    void SetString();
    void SetBlob();
    void SetUnknown();
    void LockStore();
    void UnlockStore();
    void GetCount();
    void GetItemByIndex();
    void CopyAllItems();
    void GetMajorType();
    void IsCompressedFormat();
    void IsEqual();
    void GetRepresentation();
    void FreeRepresentation();
}

[ComImport, Guid("c40a00f2-b93a-4d80-ae8c-5a1c634f58e4"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSample
{
    void GetItem();
    void GetItemType();
    void CompareItem();
    void Compare();
    void GetUINT32();
    void GetUINT64();
    void GetDouble();
    void GetGUID();
    void GetStringLength();
    void GetString();
    void GetAllocatedString();
    void GetBlobSize();
    void GetBlob();
    void GetAllocatedBlob();
    void GetUnknown();
    void SetItem();
    void DeleteItem();
    void DeleteAllItems();
    void SetUINT32();
    void SetUINT64();
    void SetDouble();
    void SetGUID();
    void SetString();
    void SetBlob();
    void SetUnknown();
    void LockStore();
    void UnlockStore();
    void GetCount();
    void GetItemByIndex();
    void CopyAllItems();
    void GetSampleFlags();
    void SetSampleFlags();
    void GetSampleTime();
    void SetSampleTime(long time);
    void GetSampleDuration();
    void SetSampleDuration(long duration);
    void GetBufferCount();
    void GetBufferByIndex();
    void ConvertToContiguousBuffer();
    void AddBuffer(IMFMediaBuffer buffer);
    void RemoveBufferByIndex();
    void RemoveAllBuffers();
    void GetTotalLength();
    void CopyToBuffer();
}

[ComImport, Guid("045fa593-8799-42b8-bc8d-8968c6453507"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFMediaBuffer
{
    void Lock(out IntPtr buffer, out int maximumLength, out int currentLength);
    void Unlock();
    void GetCurrentLength(out int length);
    void SetCurrentLength(int length);
    void GetMaxLength(out int length);
}

[ComImport, Guid("3137f1cd-fe5e-4805-a5d8-fb477448cb3d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IMFSinkWriter
{
    void AddStream(IMFMediaType target, out int stream);
    void SetInputMediaType(int stream, IMFMediaType input, IMFAttributes? encoding);
    void BeginWriting();
    void WriteSample(int stream, IMFSample sample);
    void SendStreamTick(int stream, long time);
    void PlaceMarker(int stream, IntPtr context);
    void NotifyEndOfSegment(int stream);
    void Flush(int stream);
    /// <summary>IMFSinkWriter::Finalize, under a name C# has no other use for.</summary>
    void Complete();
    void GetServiceForStream();
    void GetStatistics();
}
