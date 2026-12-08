using System;
using System.Buffers.Binary;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace Il2CppDumper.Saves
{
    /// <param name="ChecksumMismatch">The zlib adler32 does not match the data (seen in real saves; the data itself is intact).</param>
    public sealed record DecodedSave(byte[] MsgPack, bool ChecksumMismatch);

    /// <summary>Unwraps and wraps save files (optional AES-CBC, zlib); see <see cref="SaveFormat"/>.</summary>
    public static class SaveCodec
    {
        public const string CannotDecrypt = "세이브를 풀지 못했습니다(게임이 업데이트되어 암호가 바뀌었을 수 있음)";
        public const string CannotInflate = "세이브 압축을 풀지 못했습니다(파일이 손상되었을 수 있음)";
        public const string ChecksumWarning = "이 파일은 압축 검사값이 맞지 않습니다. 게임이 이 파일 대신 백업(.bak)을 읽고 있을 수 있습니다. 저장하면 올바른 값으로 고쳐집니다.";

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<SaveKey, (byte[] Key, byte[] Iv)> Derived = new();

        private static (byte[] Key, byte[] Iv) KeyAndIv(SaveKey k) => Derived.GetOrAdd(k, _ =>
        {
            using var kdf = new Rfc2898DeriveBytes(k.Password, Encoding.UTF8.GetBytes(k.Salt), k.Iterations, HashAlgorithmName.SHA1);
            var key = kdf.GetBytes(16);
            var iv = kdf.GetBytes(16);
            return (key, iv);
        });

        /// <param name="key">The file's AES key, or null when it is only compressed.</param>
        public static DecodedSave Decode(byte[] file, SaveKey key)
        {
            var compressed = file;
            if (key != null)
            {
                try
                {
                    using var cipher = Aes.Create();
                    var (k, iv) = KeyAndIv(key);
                    cipher.Key = k;
                    compressed = cipher.DecryptCbc(file, iv, PaddingMode.PKCS7);
                }
                catch (CryptographicException)
                {
                    throw new SaveFormatException(CannotDecrypt);
                }
                if (!IsZlibHeader(compressed))
                {
                    throw new SaveFormatException(CannotDecrypt); // a wrong key that happened to leave valid padding
                }
            }
            return Inflate(compressed);
        }

        public static byte[] Encode(byte[] msgPack, SaveKey key)
        {
            var output = new MemoryStream();
            using (var z = new ZLibStream(output, CompressionLevel.Optimal, leaveOpen: true))
            {
                z.Write(msgPack);
            }
            var compressed = output.ToArray();
            if (key == null)
            {
                return compressed;
            }
            using var cipher = Aes.Create();
            var (k, iv) = KeyAndIv(key);
            cipher.Key = k;
            return cipher.EncryptCbc(compressed, iv, PaddingMode.PKCS7);
        }

        private static bool IsZlibHeader(byte[] d)
            => d.Length >= 6 && (d[0] & 0x0f) == 8 && (d[0] << 8 | d[1]) % 31 == 0 && (d[1] & 0x20) == 0;

        /// <summary>
        /// zlib = 2-byte header, deflate data, big-endian adler32. The data is inflated without trusting the stored
        /// checksum; then the file with the computed checksum must read as a complete zlib stream, which proves the deflate
        /// data ends exactly where the last four bytes begin (nothing unknown is appended).
        /// </summary>
        private static DecodedSave Inflate(byte[] d)
        {
            if (!IsZlibHeader(d))
            {
                throw new SaveFormatException(CannotInflate);
            }
            byte[] data;
            try
            {
                using var raw = new DeflateStream(new MemoryStream(d, 2, d.Length - 6), CompressionMode.Decompress);
                var output = new MemoryStream();
                raw.CopyTo(output);
                data = output.ToArray();
            }
            catch (InvalidDataException)
            {
                throw new SaveFormatException(CannotInflate);
            }
            var computed = Adler32(data);
            var stored = BinaryPrimitives.ReadUInt32BigEndian(d.AsSpan(d.Length - 4));
            var candidate = (byte[])d.Clone();
            BinaryPrimitives.WriteUInt32BigEndian(candidate.AsSpan(candidate.Length - 4), computed);
            try
            {
                using var z = new ZLibStream(new MemoryStream(candidate), CompressionMode.Decompress);
                var output = new MemoryStream();
                z.CopyTo(output);
                if (!output.ToArray().AsSpan().SequenceEqual(data))
                {
                    throw new SaveFormatException(CannotInflate);
                }
            }
            catch (InvalidDataException)
            {
                throw new SaveFormatException(CannotInflate);
            }
            return new DecodedSave(data, stored != computed);
        }

        private static uint Adler32(byte[] data)
        {
            const uint Mod = 65521;
            uint a = 1, b = 0;
            foreach (var x in data)
            {
                a = (a + x) % Mod;
                b = (b + a) % Mod;
            }
            return b << 16 | a;
        }
    }
}
