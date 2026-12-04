using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Diagnostics.Contracts;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Xml.Linq;
using UELib.Branch;
using UELib.Core;
using UELib.Decoding;
using UELib.Flags;
using UELib.Services;

namespace UELib
{
    public interface IUnrealArchive
    {
        UnrealPackage Package { get; }
        uint Version { get; }
        uint LicenseeVersion { get; }
        uint UE4Version { get; }

        bool BigEndianCode { get; }
    }

    public interface IUnrealStream : IUnrealArchive, IDisposable
    {
        UnrealPackage Package { get; }

        [Obsolete("To be deprecated; ideally we want to pass the UnrealReader directly to the Deserialize methods.")]
        UnrealReader UR { get; }

        [Obsolete("To be deprecated; ideally we want to pass the UnrealWriter directly to the Serialize methods.")]
        UnrealWriter UW { get; }

        IBufferDecoder? Decoder { get; set; }
        IPackageSerializer Serializer { get; set; }

        long Position { get; set; }
        long Length { get; }

        // HACK: To be deprecated, but for now we need this to help us retrieve the absolute position when serializing within an UObject's buffer.
        long AbsolutePosition { get; set; }

        // We need to virtualize this so we can override the logic to track where objects are read.
        T ReadObject<T>() where T : UObject;

        // We need to virtualize this so we can override the logic to track where objects are written.
        void WriteObject<T>(T value) where T : UObject;

        // We need to virtualize this so we can override the logic to track where names are read.
        UName ReadName();

        // We need to virtualize this so we can override the logic to track where names are written.
        void WriteName(in UName value);

        void Skip(int bytes);

        int Read(byte[] buffer, int index, int count);
        long Seek(long offset, SeekOrigin origin);

        public IUnrealStream Record(string name, object? value);
        public void ConformRecordPosition();

        [Obsolete("Use ReadObject or ReadIndex instead")]
        int ReadObjectIndex();

        [Obsolete("Use ReadObject")]
        UObject ParseObject(int index);

        [Obsolete("use ReadName instead")]
        int ReadNameIndex();

        [Obsolete("use ReadName instead")]
        int ReadNameIndex(out int num);

        [Obsolete("Use ReadName")]
        string ParseName(int index);
    }

    public class UnrealWriter : BinaryWriter
    {
        private readonly byte[] _IndexBuffer = new byte[5];

        public UnrealWriter(IUnrealArchive archive, Stream baseStream) : base(baseStream) => Archive = archive;

        public IUnrealArchive Archive { get; private set; }

        [Obsolete("See WriteString")]
        public void WriteText(string s) => WriteString(s);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private static bool IsUnicode(string s) => s.Any(c => c >= 127);

        public void WriteString(string s)
        {
            if (!IsUnicode(s))
            {
                int length = s.Length + 1;
                WriteIndex(length);
                foreach (byte c in s)
                {
                    BaseStream.WriteByte(c);
                }

                BaseStream.WriteByte(0);
            }
            else
            {
                int length = s.Length + 1;
                WriteIndex(-length);
                foreach (char c in s)
                {
                    Write((short)c);
                }

                BaseStream.WriteByte(0);
                BaseStream.WriteByte(0);
            }
        }

        public void WriteAnsi(string s)
        {
            byte[] data = UnrealEncoding.ANSI.GetBytes(s);
            // TODO: Byte-order
            BaseStream.Write(data, 0, data.Length);
            BaseStream.WriteByte(0);
        }

        public void WriteUnicode(string s)
        {
            byte[] data = UnrealEncoding.Unicode.GetBytes(s);
            // TODO: Byte-order
            BaseStream.Write(data, 0, data.Length);
            BaseStream.WriteByte(0);
            BaseStream.WriteByte(0);
        }

        public void WriteCompactIndex(int index)
        {
            bool isNegated = index < 0;
            index = Math.Abs(index);
            byte b0 = (byte)(index < 0x40 ? index : (index & 0x3F) | 0x40);

            if (isNegated)
            {
                b0 |= 0x80;
            }

            BaseStream.WriteByte(b0);
            if ((b0 & 0x40) == 0)
            {
                return;
            }

            index >>= 6;
            byte b1 = (byte)(index < 0x80 ? index : (index & 0x7F) | 0x80);
            BaseStream.WriteByte(b1);

            if ((b1 & 0x80) == 0)
            {
                return;
            }

            index >>= 7;
            byte b2 = (byte)(index < 0x80 ? index : (index & 0x7F) | 0x80);
            BaseStream.WriteByte(b2);

            if ((b2 & 0x80) == 0)
            {
                return;
            }

            index >>= 7;
            byte b3 = (byte)(index < 0x80 ? index : (index & 0x7F) | 0x80);
            BaseStream.WriteByte(b3);

            if ((b3 & 0x80) == 0)
            {
                return;
            }

            byte b4 = (byte)(index >> 7);
            BaseStream.WriteByte(b4);
        }

        public void WriteIndex(int index)
        {
            if (Archive.Version >= (uint)PackageObjectLegacyVersion.CompactIndexDeprecated)
            {
                Write(index);
                return;
            }
#if ADVENT
            // FIXME: Implement a ReadIndex serializer class so we can override this logic.
            if (Archive.Package.Build == UnrealPackage.GameBuild.BuildName.Advent &&
                Archive.Version >= 144)
            {
                Write(index);
                return;
            }
#endif
            WriteCompactIndex(index);
        }

        /// <summary>
        /// Serializes a <seealso cref="UName"/>
        /// TODO: Version logic should be wrapped by an overlaying stream instead.
        /// </summary>
        public void WriteName(in UName value)
        {
#if LEAD
            if (Archive.Package.Build == BuildGeneration.Lead)
            {
                Write((uint)value.Index | ((uint)(value.Number + 1) << 19));

                return;
            }
#endif
#if R6
            if (Archive.Package.Build == UnrealPackage.GameBuild.BuildName.R6Vegas)
            {
                Write(value.Index | ((value.Number + 1) << 18));

                return;
            }
#endif
            WriteIndex(value.Index);

#if SHADOWSTRIKE
            if (Archive.Package.Build == BuildGeneration.ShadowStrike)
            {
                LibServices.LogService.SilentException(new NotSupportedException("Writing index 0 for ShadowStrike."));
                WriteIndex(0);
            }
#endif
            if (Archive.Version >= (uint)PackageObjectLegacyVersion.NumberAddedToName
#if BIOSHOCK
                || Archive.Package.Build == UnrealPackage.GameBuild.BuildName.BioShock
#endif
               )
            {
                Write(value.Number + 1);
            }
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing)
            {
                return;
            }

            Archive = null;
        }
    }

    /// <summary>
    ///     Wrapper for Streams with specific functions for deserializing UELib.UnrealPackage.
    /// </summary>
    public class UnrealReader : BinaryReader
    {
        private readonly byte[] _IndexBuffer = new byte[5];

        // Allow bulk reading of strings if the package is not big endian encoded.
        // Generally this is the case for most packages, but some games have big endian encoded packages, where a string is serialized per byte.
        private bool CanBulkRead => Archive.BigEndianCode == false; // Must get, because this is not initialized before the constructor initiation.

        // Dirty hack to implement crypto-reading, pending overhaul ;)
        public UnrealReader(IUnrealArchive archive, Stream baseStream) : base(baseStream) => Archive = archive;

        public IUnrealArchive Archive { get; private set; }

        // Replace the BinaryReader.ReadByte to dispose of the virtualized call.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        private byte ReadByte()
        {
            int b = BaseStream.ReadByte();
            if (b == -1)
            {
                throw new EndOfStreamException();
            }

            return (byte)b;
        }

        /// <summary>Reads a string from the current stream.</summary>
        /// <param name="length">The length in characters; a negative length indicates an unicode string.</param>
        /// <returns>The string being read with the null termination cut off.</returns>
        public string ReadString(int length)
        {
            int size = length < 0
                ? -length
                : length;
            // A misread length would otherwise pre-allocate gigabytes; fail like any other overrun instead.
            long byteSize = length < 0 ? -(long)length * 2 : length;
            if (BaseStream.CanSeek && byteSize > BaseStream.Length - BaseStream.Position)
            {
                throw new EndOfStreamException(
                    $"String length {length} exceeds the {BaseStream.Length - BaseStream.Position} remaining bytes at position {BaseStream.Position}");
            }

            if (length > 0) // ANSI
            {
                byte[] chars = new byte[size];
#if SHADOWSTRIKE
                // Ugly, re-factor when we have a versioned UnrealReader stream.
                // We could bulk read this and then step back to decrypt, but that's a bit of a hassle.
                if (Archive.Package.Build == BuildGeneration.ShadowStrike && Archive.LicenseeVersion >= 175)
                {
                    for (int i = 0; i < chars.Length; ++i)
                    {
                        BaseStream.Read(chars, i, 1);
                        chars[i] ^= (byte)(((IUnrealStream)Archive).AbsolutePosition - 1);
                    }
                }
                else
#endif
                if (CanBulkRead)
                {
                    BaseStream.Read(chars, 0, chars.Length);
                }
                else
                {
                    for (int i = 0; i < chars.Length; ++i)
                    {
                        BaseStream.Read(chars, i, 1);
                    }
                }

                return chars[size - 1] == '\0'
                    ? UnrealEncoding.ANSI.GetString(chars, 0, chars.Length - 1)
                    : UnrealEncoding.ANSI.GetString(chars, 0, chars.Length);
            }

            if (length < 0) // UNICODE
            {
#if SHADOWSTRIKE
                // Ugly, re-factor when we have a versioned UnrealReader stream.
                // We could bulk read this and then step back to decrypt, but that's a bit of a hassle.
                if (Archive.Package.Build == BuildGeneration.ShadowStrike && Archive.LicenseeVersion >= 175)
                {
                    char[] chars = new char[size];
                    for (int i = 0; i < chars.Length; ++i)
                    {
                        char w = (char)ReadInt16();
                        chars[i] = (char)(w ^ (short)(((IUnrealStream)Archive).AbsolutePosition - 1));
                    }

                    return chars[size - 1] == '\0'
                        ? new string(chars, 0, chars.Length - 1)
                        : new string(chars);
                }
#endif
                if (CanBulkRead)
                {
                    byte[] chars = new byte[size * 2];
                    BaseStream.Read(chars, 0, chars.Length);

                    return chars[(size * 2) - 2] == '\0' && chars[(size * 2) - 1] == '\0'
                        ? UnrealEncoding.Unicode.GetString(chars, 0, chars.Length - 2)
                        : UnrealEncoding.Unicode.GetString(chars, 0, chars.Length);
                }
                else
                {
                    char[] chars = new char[size];
                    for (int i = 0; i < chars.Length; ++i)
                    {
                        char w = (char)ReadInt16();
                        chars[i] = w;
                    }

                    return chars[size - 1] == '\0'
                        ? new string(chars, 0, chars.Length - 1)
                        : new string(chars);
                }
            }

            return string.Empty;
        }

        /// <summary>Reads a length prefixed string from the current stream.</summary>
        /// <returns>The string being read with the null termination cut off.</returns>
        public override string ReadString()
        {
            int unfixedSize = ReadIndex();
#if BIOSHOCK
            // TODO: Make this a build option instead.
            if (Archive.Package.Build == BuildGeneration.Vengeance &&
                Archive.Version >= 135)
            {
                unfixedSize = -unfixedSize;
            }
#endif
            return ReadString(unfixedSize);
        }

        [Obsolete("See ReadString")]
        public string ReadText() => ReadString();

        public string ReadAnsi()
        {
            var strBytes = new List<byte>();
        nextChar:
            byte c = (byte)BaseStream.ReadByte();
            if (c != '\0')
            {
                strBytes.Add(c);
                goto nextChar;
            }

            string s = UnrealEncoding.ANSI.GetString(strBytes.ToArray());
            return s;
        }

        public string ReadUnicode()
        {
            var strBytes = new List<byte>();
        nextWord:
            short w = ReadInt16();
            if (w != 0)
            {
                strBytes.Add((byte)w);
                strBytes.Add((byte)(w >> 8));
                goto nextWord;
            }

            string s = UnrealEncoding.Unicode.GetString(strBytes.ToArray());
            return s;
        }

        /// <summary>Reads a compact 1-5-byte signed integer from the current stream.</summary>
        /// <returns>A 4-byte signed integer read from the current stream.</returns>
        public int ReadCompactIndex()
        {
            int index = 0;

            byte b0 = ReadByte();
            if ((b0 & 0x40) != 0)
            {
                byte b1 = ReadByte();
                if ((b1 & 0x80) != 0)
                {
                    byte b2 = ReadByte();
                    if ((b2 & 0x80) != 0)
                    {
                        byte b3 = ReadByte();
                        if ((b3 & 0x80) != 0)
                        {
                            byte b4 = ReadByte();
                            index = b4;
                        }

                        index = (index << 7) | (b3 & 0x7F);
                    }

                    index = (index << 7) | (b2 & 0x7F);
                }

                index = (index << 7) | (b1 & 0x7F);
            }

            index = (index << 6) | (b0 & 0x3F);

            if ((b0 & 0x80) != 0)
            {
                index *= -1;
            }

            return index;
        }

        /// <summary>Reads an index from the current stream.</summary>
        /// <returns>A 4-byte signed integer read from the current stream.</returns>
        public int ReadIndex()
        {
            if (Archive.Version >= (uint)PackageObjectLegacyVersion.CompactIndexDeprecated)
            {
                return ReadInt32();
            }
#if ADVENT
            // FIXME: Implement a ReadIndex serializer class so we can override this logic.
            if (Archive.Package.Build == UnrealPackage.GameBuild.BuildName.Advent &&
                Archive.Version >= 144)
            {
                return ReadInt32();
            }
#endif
            return ReadCompactIndex();
        }

        /// <summary>
        /// Deserializes a <seealso cref="UName"/> from the base stream.
        /// TODO: Version logic should be wrapped by an overlaying stream instead.
        /// </summary>
        /// <returns>A unique UName representing the number and index to a <seealso cref="UNameTableItem"/></returns>
        public UName ReadName()
        {
            int index, number;
#if LEAD
            if (Archive.Package.Build == BuildGeneration.Lead)
            {
                // Blacklist_DX11_game.exe: UObject::GetName 0x432250, FName load 0x4D2530. Base 0x400000
                // bit 18 is some kind of engine flag, actual number starts at bit 19
                uint packed = ReadUInt32();
                number = (int)(packed >> 19) - 1;
                index = (int)(packed & 0x3FFFF);

                return new UName(Archive.Package.Names[index], number);
            }
#endif
#if R6
            if (Archive.Package.Build == UnrealPackage.GameBuild.BuildName.R6Vegas)
            {
                // Some changes were made with licensee version 71, but I couldn't make much sense of it.
                index = ReadInt32();
                number = (index >> 18) - 1;
                index &= 0x3FFFF;

                // only the 18 lower bits are used.
                return new UName(Archive.Package.Names[index], number);
            }
#endif
            index = ReadIndex();
            number = -1;

#if SHADOWSTRIKE
            if (Archive.Package.Build == BuildGeneration.ShadowStrike)
            {
                int externalIndex = ReadIndex();
            }
#endif
            if (Archive.Version >= (uint)PackageObjectLegacyVersion.NumberAddedToName
#if BIOSHOCK
                || Archive.Package.Build == UnrealPackage.GameBuild.BuildName.BioShock
#endif
               )
            {
                number = ReadInt32() - 1;
            }

            return new UName(Archive.Package.Names[index], number);
        }

        [Obsolete]
        // HACK: Specific builds logic should be displaced by a specialized stream.

        public int ReadNameIndex(out int num)
        {
            int index;
#if LEAD
            if (Archive.Package.Build == BuildGeneration.Lead)
            {
                uint packed = ReadUInt32();
                num = (int)(packed >> 19) - 1;

                return (int)(packed & 0x3FFFF);
            }
#endif
#if R6
            if (Archive.Package.Build == UnrealPackage.GameBuild.BuildName.R6Vegas)
            {
                // Some changes were made with licensee version 71, but I couldn't make much sense of it.
                index = ReadInt32();
                num = (index >> 18) - 1;

                // only the 18 lower bits are used.
                return index & 0x3FFFF;
            }
#endif
            index = ReadIndex();
#if SHADOWSTRIKE
            if (Archive.Package.Build == BuildGeneration.ShadowStrike)
            {
                int externalIndex = ReadIndex();
            }
#endif
            if (Archive.Version >= (uint)PackageObjectLegacyVersion.NumberAddedToName
#if BIOSHOCK
                || Archive.Package.Build == UnrealPackage.GameBuild.BuildName.BioShock
#endif
               )
            {
                num = ReadInt32() - 1;
                return index;
            }

            num = -1;
            return index;
        }

        [Obsolete("UE Explorer - Hex Viewer")]
        public static int ReadIndexFromBuffer(byte[] value, IUnrealStream stream)
        {
            if (stream.Version >= (uint)PackageObjectLegacyVersion.CompactIndexDeprecated)
            {
                return BitConverter.ToInt32(value, 0);
            }

            int index = 0;
            byte b0 = value[0];
            if ((b0 & 0x40) != 0)
            {
                byte b1 = value[1];
                if ((b1 & 0x80) != 0)
                {
                    byte b2 = value[2];
                    if ((b2 & 0x80) != 0)
                    {
                        byte b3 = value[3];
                        if ((b3 & 0x80) != 0)
                        {
                            byte b4 = value[4];
                            index = b4;
                        }

                        index = (index << 7) + (b3 & 0x7F);
                    }

                    index = (index << 7) + (b2 & 0x7F);
                }

                index = (index << 7) + (b1 & 0x7F);
            }

            return (b0 & 0x80) != 0 // The value is negative or positive?.
                ? -((index << 6) + (b0 & 0x3F))
                : (index << 6) + (b0 & 0x3F);
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);
            if (!disposing)
            {
                return;
            }

            Archive = null;
        }
    }

    /// <summary>
    ///     A big endian encoded stream that reverses the buffer after read or before write.
    /// </summary>
    internal sealed class BigEndianEncodedStream(Stream baseStream) : Stream
    {
        public override void Flush() => baseStream.Flush();

        public override long Seek(long offset, SeekOrigin origin) => baseStream.Seek(offset, origin);
        public override void SetLength(long value) => baseStream.SetLength(value);

        public override int Read(byte[] buffer, int index, int count)
        {
            int byteCount = baseStream.Read(buffer, index, count);

            // Reverse every read (FIXME: SLOW)
            Array.Reverse(buffer, 0, byteCount);

            return byteCount;
        }
        public override void Write(byte[] buffer, int offset, int count)
        {
            // Reverse every read (FIXME: SLOW)
            Array.Reverse(buffer, 0, buffer.Length);

            baseStream.Write(buffer, offset, count);
        }

        public override bool CanRead => baseStream.CanRead;
        public override bool CanSeek => baseStream.CanSeek;
        public override bool CanWrite => baseStream.CanWrite;
        public override long Length => baseStream.Length;
        public override long Position
        {
            get => baseStream.Position;
            set => baseStream.Position = value;
        }

        protected override void Dispose(bool disposing) => baseStream.Dispose();
    }

    public class UPackageFileStream : FileStream
    {
        protected UPackageFileStream(string path, FileMode mode, FileAccess access, FileShare share) : base(path, mode,
            access, share)
        {
        }

        public IBufferDecoder? Decoder { get; set; }
        public IPackageSerializer? Serializer { get; set; }

        public override int Read(byte[] buffer, int index, int count)
        {
            long p = Position;
            int byteCount = base.Read(buffer, index, count);
            Decoder?.DecodeRead(p, buffer, index, count);
            return byteCount;
        }

        public override int ReadByte()
        {
            if (Decoder == null)
            {
                return base.ReadByte();
            }

            unsafe
            {
                long p = Position;
                byte b = (byte)base.ReadByte();
                Decoder?.DecodeByte(p, &b);
                return b;
            }
        }
    }

    public class UPackageStream : UPackageFileStream, IUnrealStream
    {
        public UPackageStream(string path, FileMode mode, FileAccess access) : base(path, mode, access,
            FileShare.ReadWrite)
        {
            InitBuffer();
        }

        private UnrealReader Reader { get; set; }

        internal UnrealWriter Writer { get; set; }

        [Obsolete]
        public long LastPosition { get; set; }

        public bool IsChunked => Package.CompressedChunks != null && Package.CompressedChunks.Any();
        public UnrealPackage Package { get; private set; }

        public uint Version => Package.Version;
        public uint LicenseeVersion => Package.LicenseeVersion;
        public uint UE4Version => Package.Summary.UE4Version;

        UnrealReader IUnrealStream.UR => Reader;

        UnrealWriter IUnrealStream.UW => Writer;

        public long AbsolutePosition
        {
            get => Position;
            set => Position = value;
        }

        public bool BigEndianCode { get; private set; }

        public override int Read(byte[] buffer, int index, int count)
        {
            int byteCount = base.Read(buffer, index, count);

            if (BigEndianCode && byteCount > 1)
            {
                Array.Reverse(buffer, 0, byteCount);
            }

            return byteCount;
        }

        public IUnrealStream Record(string name, object value)
        {
            return this;
        }

        public void ConformRecordPosition()
        {
            // Do nothing, we don't record anything for this stream.
        }

        [Obsolete]
        public int ReadObjectIndex() => Reader.ReadIndex();

        [Obsolete]
        public UObject ParseObject(int index) => Package.IndexToObject(index);

        [Obsolete]
        public int ReadNameIndex() => Reader.ReadNameIndex(out int _);

        [Obsolete]
        public string ParseName(int index) => Package.Names[index].Name;

        [Obsolete]
        public int ReadNameIndex(out int num) => Reader.ReadNameIndex(out num);

        public T? ReadObject<T>() where T : UObject
        {
            int index = Reader.ReadIndex();
            return (T)Package.IndexToObject(index);
        }

        public void WriteObject<T>(T? value) where T : UObject
        {
            Writer.WriteIndex((int)value);
        }

        public UName ReadName()
        {
            return Reader.ReadName();
        }

        public void WriteName(in UName value)
        {
            Writer.WriteName(value);
        }

        public void Skip(int byteCount) => Position += byteCount;

        private void InitBuffer()
        {
            if (CanRead && Reader == null)
            {
                Reader = new UnrealReader(this, this);
            }

            if (CanWrite && Writer == null)
            {
                Writer = new UnrealWriter(this, this);
            }
        }

        public void PostInit(UnrealPackage package)
        {
            Package = package;

            if (!CanRead)
            {
                return;
            }

            Decoder?.PreDecode(this);

            byte[] bytes = new byte[4];
            int byteCount = base.Read(bytes, 0, 4);
            Contract.Assert(byteCount == 4);
            uint readSignature = BitConverter.ToUInt32(bytes, 0);
            if (readSignature == UnrealPackage.Signature_BigEndian)
            {
                Console.WriteLine("Encoding:BigEndian");
                BigEndianCode = true;
            }

            if (!UnrealConfig.SuppressSignature
                && readSignature != UnrealPackage.Signature
                && readSignature != UnrealPackage.Signature_BigEndian)
            {
                throw new FileLoadException(package.PackageName + " isn't an UnrealPackage!");
            }

            Package.Summary.Tag = readSignature;

            Position = 4;
        }

        public int EndianAgnosticRead(byte[] buffer, int index, int count)
        {
            int length = base.Read(buffer, index, count);
            return length;
        }

        protected override void Dispose(bool disposing)
        {
            base.Dispose(disposing);

            if (disposing)
            {
                Reader = null;
                Writer = null;
            }
        }
    }

    /// <summary>
    ///    A stream that decodes the buffer on read.
    /// </summary>
    /// <param name="decoder">the input decoder.</param>
    /// <param name="buffer">the buffer to decode.</param>
    /// <param name="origin">the position in the package.</param>
    internal sealed class MemoryDecoderStream(IBufferDecoder decoder, byte[] buffer, long origin)
        : MemoryStream(buffer, false)
    {
        public override int Read(byte[] buffer, int index, int count)
        {
            long absolutePosition = Position + origin;
            int byteCount = base.Read(buffer, index, count);

            decoder.DecodeRead(absolutePosition, buffer, index, count);

            return byteCount;
        }

        public override int ReadByte()
        {
            unsafe
            {
                byte[] buffer = new byte[1];
                long absolutePosition = Position + origin;
                int byteCount = base.Read(buffer, 0, 1);
                if (byteCount == 0)
                {
                    return -1;
                }

                fixed (byte* ptr = &buffer[0])
                {
                    decoder.DecodeByte(absolutePosition, ptr);

                    return *ptr;
                }
            }
        }
    }

    public class UObjectStream : IUnrealStream
    {
        public readonly Stream BaseStream;

        private readonly long _Origin;
        private long _PeekStartPosition;

        [Obsolete("A buffer is necessary", true)]
        public UObjectStream(IUnrealStream packageStream)
        {
            throw new NotImplementedException();
        }

        public UObjectStream(IUnrealStream packageStream, Stream baseStream, long origin = 0)
        {
            Package = packageStream.Package;
            _Origin = origin;

            if (packageStream.BigEndianCode)
            {
                baseStream = new BigEndianEncodedStream(baseStream);
            }

            if (baseStream.CanRead)
            {
                Reader = new UnrealReader(this, baseStream);
            }

            if (baseStream.CanWrite)
            {
                Writer = new UnrealWriter(this, baseStream);
            }

            BaseStream = baseStream;
        }

        public UObjectStream(IUnrealStream packageStream, byte[] buffer, long origin = 0)
            : this(packageStream, new MemoryStream(buffer, false), origin)
        {
        }

        public string Name => Package.Stream.Name;

        private UnrealReader Reader { get; set; }
        private UnrealWriter Writer { get; set; }

        [Obsolete("Displaced")]
        public long LastPosition { get; set; }

        public UnrealPackage Package { get; }

        public uint Version => Package.Version;
        public uint LicenseeVersion => Package.LicenseeVersion;
        public uint UE4Version => Package.Summary.UE4Version;

        [Obsolete]
        public IBufferDecoder Decoder { get; set; }
        public IPackageSerializer Serializer { get; set; }
        UnrealReader IUnrealStream.UR => Reader;
        UnrealWriter IUnrealStream.UW => Writer;

        public long Position
        {
            get => BaseStream.Position;
            set => BaseStream.Position = value;
        }

        public long Length
        {
            get => BaseStream.Length;
            set => BaseStream.SetLength(value);
        }

        /// <summary>
        ///    The position inclusive of the object offset in the package.
        /// </summary>
        public long AbsolutePosition
        {
            get => Position + _Origin;
            set => Position = value - _Origin;
        }

        public bool BigEndianCode => Package.Stream.BigEndianCode;

        // We need this implementation to keep the interface extensions working.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public int Read(byte[] buffer, int index, int count)
        {
            int byteCount = Reader.Read(buffer, index, count);

            return byteCount;
        }

        public virtual IUnrealStream Record(string name, object value)
        {
            return this;
        }

        public virtual void ConformRecordPosition()
        {
        }

        public long Seek(long offset, SeekOrigin origin) => BaseStream.Seek(offset, origin);
        public void Close() => BaseStream.Close();

        [Obsolete]
        public int ReadObjectIndex() => Reader.ReadIndex();

        [Obsolete]
        public UObject ParseObject(int index) => Package.IndexToObject(index);

        [Obsolete]
        public int ReadNameIndex() => Reader.ReadNameIndex(out int _);

        [Obsolete]
        public string ParseName(int index) => Package.Names[index].Name;

        [Obsolete]
        public int ReadNameIndex(out int num) => Reader.ReadNameIndex(out num);

        public T? ReadObject<T>() where T : UObject
        {
            int index = Reader.ReadIndex();
            return (T?)Package.IndexToObject(index);
        }

        public void WriteObject<T>(T? value) where T : UObject
        {
            Writer.WriteIndex((int)value);
        }

        public UName ReadName()
        {
            return Reader.ReadName();
        }

        public void WriteName(in UName value)
        {
            Writer.WriteName(value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public void Skip(int byteCount) => Position += byteCount;

        /// <summary>
        ///     Start peeking, without advancing the stream position.
        /// </summary>
        public void StartPeek() => _PeekStartPosition = Position;

        public void StartPeek(long position)
        {
            _PeekStartPosition = Position;
            Position = position;
        }

        /// <summary>
        ///     Stop peeking, the original position is restored.
        /// </summary>
        public void EndPeek() => Position = _PeekStartPosition;

        /// <summary>
        /// </summary>
        [Obsolete("Use Dispose directly")]
        internal void DisposeBuffer()
        {
            Dispose();
        }

        public void Dispose()
        {
            BaseStream.Dispose();

            if (Reader != null)
            {
                Reader.Dispose();
                Reader = null;
            }

            if (Writer != null)
            {
                Writer.Dispose();
                Writer = null;
            }
        }
    }

    // ReSharper disable once ClassNeverInstantiated.Global
    public sealed class UObjectRecordStream : UObjectStream
    {
#if BINARYMETADATA
        private long _LastRecordPosition;
#endif
        public UObjectRecordStream(IUnrealStream packageStream, byte[] buffer, long origin = 0)
            : base(packageStream, buffer, origin)
        {
        }

        public UObjectRecordStream(IUnrealStream packageStream, MemoryStream baseStream, long origin = 0)
            : base(packageStream, baseStream, origin)
        {
        }
#if BINARYMETADATA
        public BinaryMetaData BinaryMetaData { get; } = new();

        /// <summary>
        ///     TODO: Move this feature into a stream.
        ///     Outputs the present position and the value of the parsed object.
        ///     Only called in the DEBUGBUILD!
        /// </summary>
        /// <param name="varName">The struct that was read from the previous buffer position.</param>
        /// <param name="varObject">The struct's value that was read.</param>
        public override IUnrealStream Record(string varName, object? varObject = null)
        {
            long size = Position - _LastRecordPosition;
            BinaryMetaData.AddField(varName, varObject, _LastRecordPosition, size);
            _LastRecordPosition = Position;

            return this;
        }
#endif

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override void ConformRecordPosition() => _LastRecordPosition = Position;
    }

    /// <summary>
    ///     Methods that shouldn't be duplicated between UObjectStream and UPackageStream.
    /// </summary>
    [Obsolete("Pending deprecation")]
    public static class UnrealStreamImplementations
    {
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static byte ReadByte(this IUnrealStream stream) => stream.UR.ReadByte();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadUShort(this IUnrealStream stream) => stream.UR.ReadUInt16();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static uint ReadUInt32(this IUnrealStream stream) => stream.UR.ReadUInt32();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ulong ReadUInt64(this IUnrealStream stream) => stream.UR.ReadUInt64();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static short ReadInt16(this IUnrealStream stream) => stream.UR.ReadInt16();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static ushort ReadUInt16(this IUnrealStream stream) => stream.UR.ReadUInt16();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ReadInt32(this IUnrealStream stream) => stream.UR.ReadInt32();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long ReadInt64(this IUnrealStream stream) => stream.UR.ReadInt64();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float ReadFloat(this IUnrealStream stream) => stream.UR.ReadSingle();

        [Obsolete("See ReadString")]
        public static string ReadText(this IUnrealStream stream) => stream.UR.ReadString();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static string ReadString(this IUnrealStream stream) => stream.UR.ReadString();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static string ReadAnsiNullString(this IUnrealStream stream) => stream.UR.ReadAnsi();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static string ReadUnicodeNullString(this IUnrealStream stream) => stream.UR.ReadUnicode();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool ReadBool(this IUnrealStream stream)
        {
            int value = stream.UR.ReadInt32();
            Debug.Assert(value <= 1, $"Unexpected value '{value}' for a boolean");
            return Convert.ToBoolean(value);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ReadIndex(this IUnrealStream stream) => stream.UR.ReadIndex();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UObject ReadObject(this IUnrealStream stream) => stream.ReadObject<UObject>();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static T ReadObject<T>(this IUnrealStream stream) where T : UObject => stream.ReadObject<T>();

        [Obsolete("To be deprecated")]
        public static string ReadName(this IUnrealStream stream) => stream.ReadName();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static UName ReadNameReference(this IUnrealStream stream) => stream.ReadName();

        /// <summary>
        ///     Use this to read a compact integer for Arrays/Maps.
        ///     TODO: Use a custom PackageStream and override ReadLength.
        /// </summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int ReadLength(this IUnrealStream stream)
        {
#if VANGUARD
            if (stream.Package.Build == UnrealPackage.GameBuild.BuildName.Vanguard_SOH)
            {
                return stream.ReadInt32();
            }
#endif
            return stream.ReadIndex();
        }

        /// <summary>
        ///     Throws if <paramref name="count"/> elements cannot fit in the remaining bytes (each element takes at least one byte).
        ///     A misread count would otherwise pre-allocate gigabytes before the read fails.
        /// </summary>
        private static int CheckCount(IUnrealStream stream, int count)
        {
            long remaining = stream.Length - stream.Position;
            if (count < 0 || count > remaining)
            {
                throw new EndOfStreamException(
                    $"Element count {count} exceeds the {remaining} remaining bytes at position {stream.Position}");
            }

            return count;
        }

        /// <summary>
        ///     <see cref="ReadLength"/> for in-stream arrays and maps, validated with <see cref="CheckCount"/>.
        /// </summary>
        private static int ReadCount(this IUnrealStream stream) => CheckCount(stream, stream.ReadLength());

        public static void ReadArray<T>(this IUnrealStream stream, out UArray<T> array)
            where T : IUnrealDeserializableClass, new()
        {
            int c = stream.ReadCount();
            array = new UArray<T>(c);
            for (int i = 0; i < c; ++i)
            {
                var element = new T();
                element.Deserialize(stream);
                array.Add(element);
            }
        }

        public static void ReadArray<T>(this IUnrealStream stream, out UArray<T> array, int count)
            where T : IUnrealDeserializableClass, new()
        {
            array = new UArray<T>(CheckCount(stream, count));
            for (int i = 0; i < count; ++i)
            {
                var element = new T();
                element.Deserialize(stream);
                array.Add(element);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ReadStruct<T>(this IUnrealStream stream, out T item)
            where T : struct, IUnrealDeserializableClass
        {
            item = new T();
            item.Deserialize(stream);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ReadStruct<T>(this IUnrealStream stream, T item)
            where T : struct, IUnrealDeserializableClass =>
            item.Deserialize(stream);

        public static unsafe void ReadStructMarshal<T>(this IUnrealStream stream, out T item)
            where T : unmanaged, IUnrealAtomicStruct
        {
            int structSize = sizeof(T);
            byte[] data = new byte[structSize];
            stream.UR.Read(data, 0, structSize);
            fixed (byte* ptr = &data[0])
            {
                item = *(T*)ptr;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ReadClass<T>(this IUnrealStream stream, out T item)
            where T : class, IUnrealDeserializableClass, new()
        {
            item = new T();
            item.Deserialize(stream);
        }

        // Can't seem to overload this :(
        public static unsafe void ReadArrayMarshal<T>(this IUnrealStream stream, out UArray<T> array, int count)
            where T : unmanaged, IUnrealAtomicStruct
        {
            int structSize = sizeof(T);
            array = new UArray<T>(CheckCount(stream, count));
            byte[] data = new byte[structSize * count];
            stream.UR.Read(data, 0, structSize * count);

            for (int i = 0; i < count; ++i)
            {
                fixed (byte* ptr = &data[i * structSize])
                {
                    var element = *(T*)ptr;
                    array.Add(element);
                }
            }
        }

        public static void ReadArray(this IUnrealStream stream, out UArray<byte> array)
        {
            int c = stream.ReadCount();
            array = new UArray<byte>(c);
            for (int i = 0; i < c; ++i)
            {
                stream.Read(out byte element);
                array.Add(element);
            }
        }

        public static void ReadArray(this IUnrealStream stream, out UArray<int> array)
        {
            int c = stream.ReadCount();
            array = new UArray<int>(c);
            for (int i = 0; i < c; ++i)
            {
                stream.Read(out int element);
                array.Add(element);
            }
        }

        public static void ReadArray(this IUnrealStream stream, out UArray<uint> array)
        {
            int c = stream.ReadCount();
            array = new UArray<uint>(c);
            for (int i = 0; i < c; ++i)
            {
                stream.Read(out uint element);
                array.Add(element);
            }
        }

        public static void ReadArray(this IUnrealStream stream, out UArray<ushort> array)
        {
            int c = stream.ReadCount();
            array = new UArray<ushort>(c);
            for (int i = 0; i < c; ++i)
            {
                stream.Read(out ushort element);
                array.Add(element);
            }
        }

        public static void ReadArray(this IUnrealStream stream, out UArray<short> array)
        {
            int c = stream.ReadCount();
            array = new UArray<short>(c);
            for (int i = 0; i < c; ++i)
            {
                stream.Read(out short element);
                array.Add(element);
            }
        }

        public static void ReadArray(this IUnrealStream stream, out UArray<float> array)
        {
            int c = stream.ReadCount();
            array = new UArray<float>(c);
            for (int i = 0; i < c; ++i)
            {
                Read(stream, out float element);
                array.Add(element);
            }
        }

        public static void ReadArray(this IUnrealStream stream, out UArray<string> array)
        {
            int c = stream.ReadCount();
            array = new UArray<string>(c);
            for (int i = 0; i < c; ++i)
            {
                string element = stream.ReadString();
                array.Add(element);
            }
        }

        public static void ReadArray(this IUnrealStream stream, out UArray<UName> array)
        {
            int c = stream.ReadCount();
            array = new UArray<UName>(c);
            for (int i = 0; i < c; ++i)
            {
                var element = stream.ReadNameReference();
                array.Add(element);
            }
        }

        public static void ReadArray(this IUnrealStream stream, out UArray<UObject> array)
        {
            int c = stream.ReadCount();
            array = new UArray<UObject>(c);
            for (int i = 0; i < c; ++i)
            {
                var element = stream.ReadObject<UObject>();
                array.Add(element);
            }
        }

        public static void ReadArray(this IUnrealStream stream, out UArray<UObject> array, int count)
        {
            array = new UArray<UObject>(CheckCount(stream, count));
            for (int i = 0; i < count; ++i)
            {
                var element = stream.ReadObject<UObject>();
                array.Add(element);
            }
        }

        public static void ReadMap(this IUnrealStream stream, out UMap<ushort, ushort> map)
        {
            int c = stream.ReadCount();
            map = new UMap<ushort, ushort>(c);
            for (int i = 0; i < c; ++i)
            {
                Read(stream, out ushort key);
                Read(stream, out ushort value);
                map.Add(key, value);
            }
        }

        public static void ReadMap<TKey, TValue>(this IUnrealStream stream, out UMap<TKey, TValue> map)
            where TKey : UName
            where TValue : UObject
        {
            int c = stream.ReadCount();
            map = new UMap<TKey, TValue>(c);
            for (int i = 0; i < c; ++i)
            {
                Read(stream, out UName key);
                Read(stream, out TValue value);
                map.Add((TKey)key, value);
            }
        }

        public static void ReadMap(this IUnrealStream stream, out UMap<string, UArray<string>> map)
        {
            int c = stream.ReadCount();
            map = new UMap<string, UArray<string>>(c);
            for (int i = 0; i < c; ++i)
            {
                Read(stream, out UName key);
                ReadArray(stream, out UArray<string> value);
                map.Add(key, value);
            }
        }

        public static void ReadMap(this IUnrealStream stream, out UMap<UObject, UName> map)
        {
            int c = stream.ReadCount();
            map = new UMap<UObject, UName>(c);
            for (int i = 0; i < c; ++i)
            {
                Read(stream, out UObject key);
                Read(stream, out UName value);
                map.Add(key, value);
            }
        }

        [Obsolete("See UGuid")]
        public static Guid ReadGuid(this IUnrealStream stream)
        {
            // A, B, C, D
            byte[] guidBuffer = new byte[16];
            stream.Read(guidBuffer, 0, 16);
            var guid = new Guid(guidBuffer);
            return guid;
        }

        public static UnrealFlags<TEnum> ReadFlags32<TEnum>(this IUnrealStream stream)
            where TEnum : Enum
        {
            stream.Package.Branch.EnumFlagsMap.TryGetValue(typeof(TEnum), out ulong[] enumMap);
            Debug.Assert(enumMap != null, nameof(enumMap) + " != null");

            ulong flags = stream.UR.ReadUInt32();
            return new UnrealFlags<TEnum>(flags, enumMap);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read<T>(this IUnrealStream stream, out UnrealFlags<T> value) where T : Enum =>
            value = ReadFlags32<T>(stream);

        public static UnrealFlags<TEnum> ReadFlags64<TEnum>(this IUnrealStream stream)
            where TEnum : Enum
        {
            stream.Package.Branch.EnumFlagsMap.TryGetValue(typeof(TEnum), out ulong[] enumMap);
            Debug.Assert(enumMap != null, nameof(enumMap) + " != null");

            ulong flags = stream.UR.ReadUInt64();
            return new UnrealFlags<TEnum>(flags, enumMap);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void VersionedDeserialize(this IUnrealStream stream, IUnrealDeserializableClass obj)
        {
            Debug.Assert(stream.Serializer != null, "stream.Serializer != null");
            stream.Serializer.Deserialize(stream, obj);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UPackageIndex value) => value = stream.UR.ReadIndex();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read<T>(this IUnrealStream stream, out T value)
            where T : UObject =>
            value = ReadObject<T>(stream);

        public static void Read<T>(this IUnrealStream stream, out IUnrealDeserializableClass item)
            where T : struct, IUnrealDeserializableClass
        {
            item = new T();
            item.Deserialize(stream);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read<T>(this IUnrealStream stream, out UBulkData<T> value)
            where T : unmanaged =>
            ReadStruct(stream, out value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UObject value) => value = ReadObject<UObject>(stream);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out string value) => value = stream.UR.ReadString();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UName value) => value = ReadNameReference(stream);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read<T>(this IUnrealStream stream, out UArray<T> array)
            where T : IUnrealSerializableClass, new() =>
            ReadArray(stream, out array);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UArray<UObject> array) => ReadArray(stream, out array);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UArray<UName> array) => ReadArray(stream, out array);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UArray<string> array) => ReadArray(stream, out array);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UArray<uint> array) => ReadArray(stream, out array);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UArray<int> array) => ReadArray(stream, out array);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UArray<short> array) => ReadArray(stream, out array);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UArray<ushort> array) => ReadArray(stream, out array);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read<TKey, TValue>(this IUnrealStream stream, out UMap<TKey, TValue> map)
            where TKey : UName
            where TValue : UObject =>
            ReadMap(stream, out map);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out UMap<ushort, ushort> map) => ReadMap(stream, out map);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, byte[] data) => stream.UR.Read(data, 0, data.Length);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out byte value) => value = stream.UR.ReadByte();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out short value) => value = stream.UR.ReadInt16();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out ushort value) => value = stream.UR.ReadUInt16();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out int value) => value = stream.UR.ReadInt32();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out uint value) => value = stream.UR.ReadUInt32();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out long value) => value = stream.UR.ReadInt64();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out ulong value) => value = stream.UR.ReadUInt64();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out float value) => value = stream.UR.ReadSingle();

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Read(this IUnrealStream stream, out bool value) => value = ReadBool(stream);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteString(this IUnrealStream stream, string value) => stream.UW.WriteString(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteAnsiNullString(this IUnrealStream stream, string value) => stream.UW.WriteAnsi(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteUnicodeNullString(this IUnrealStream stream, string value) =>
            stream.UW.WriteUnicode(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteArray<T>(this IUnrealStream stream, in UArray<T>? array)
            where T : IUnrealSerializableClass
        {
            if (array == null)
            {
                WriteIndex(stream, 0);

                return;
            }

            WriteIndex(stream, array.Count);
            foreach (var element in array)
            {
                element.Serialize(stream);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteArray(this IUnrealStream stream, in UArray<int>? array)
        {
            if (array == null)
            {
                WriteIndex(stream, 0);

                return;
            }

            WriteIndex(stream, array.Count);
            foreach (int element in array)
            {
                stream.Write(element);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteArray(this IUnrealStream stream, in UArray<byte>? array)
        {
            if (array == null)
            {
                WriteIndex(stream, 0);

                return;
            }

            WriteIndex(stream, array.Count);
            Write(stream, array.ToArray());
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteArray(this IUnrealStream stream, in UArray<string>? array)
        {
            if (array == null)
            {
                WriteIndex(stream, 0);

                return;
            }

            WriteIndex(stream, array.Count);
            foreach (string element in array)
            {
                stream.Write(element);
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, in UPackageIndex value) => stream.UW.WriteIndex(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write<T>(this IUnrealStream stream, ref T item)
            where T : struct, IUnrealSerializableClass => item.Serialize(stream);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteStruct<T>(this IUnrealStream stream, ref T item)
            where T : struct, IUnrealSerializableClass => item.Serialize(stream);

        public static unsafe void WriteStructMarshal<T>(this IUnrealStream stream, ref T item)
            where T : unmanaged, IUnrealAtomicStruct
        {
            int structSize = sizeof(T);
            byte[] data = new byte[structSize];

            fixed (void* ptr = &item)
            {
                //Marshal.Copy((IntPtr)ptr, data, 0, structSize);
                fixed (byte* dataPtr = data)
                {
                    Unsafe.CopyBlock(dataPtr, ptr, (uint)structSize);
                }
            }

            stream.UW.Write(data, 0, data.Length);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteClass<T>(this IUnrealStream stream, T item)
            where T : class, IUnrealSerializableClass, new() =>
            item.Serialize(stream);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, byte[] data) => stream.UW.Write(data, 0, data.Length);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, string value) => stream.UW.WriteString(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, UName name) => stream.WriteName(name);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write<T>(this IUnrealStream stream, ref UBulkData<T> value)
            where T : unmanaged =>
            WriteStruct(stream, ref value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, UObject obj) => stream.WriteObject(obj);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write<T>(this IUnrealStream stream, UArray<T> array)
            where T : IUnrealSerializableClass =>
            WriteArray(stream, in array);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write<T>(this IUnrealStream stream, ref UArray<T> array)
            where T : IUnrealSerializableClass =>
            WriteArray(stream, in array);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, in UArray<int> array) => WriteArray(stream, in array);

        //[MethodImpl(MethodImplOptions.AggressiveInlining)]
        //public static void Write<T>(this IUnrealStream stream, ref T item)
        //    where T : struct, IUnrealSerializableClass =>
        //    stream.WriteStruct(ref item);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, byte value) => stream.UW.Write(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, short value) => stream.UW.Write(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, ushort value) => stream.UW.Write(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, int value) => stream.UW.Write(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, uint value) => stream.UW.Write(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, long value) => stream.UW.Write(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, ulong value) => stream.UW.Write(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, float value) => stream.UW.Write(value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, bool value) => stream.UW.Write(Convert.ToInt32(value));

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void Write(this IUnrealStream stream, byte[] buffer, int index, int count) =>
            stream.UW.Write(buffer, index, count);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void WriteIndex(this IUnrealStream stream, int index) => stream.UW.WriteIndex(index);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static IUnrealStream Record(this IUnrealStream stream, string name, object? value) =>
            stream.Record(name, value);

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void ConformRecordPosition(this IUnrealStream stream) => stream.ConformRecordPosition();
    }
}
