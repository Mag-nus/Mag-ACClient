using System;
using System.Buffers.Binary;
using System.IO;
using System.Text;
using Microsoft.VisualStudio.TestTools.UnitTesting;

using Mag_ACClient.Assets;

namespace Mag_ACClient.Assets.Tests
{
    [TestClass]
    public class AviCinepakMovieTests
    {
        [TestMethod]
        public void SyntheticCinepakAvi_DecodesIntraInterStripsAndPcmAudio()
        {
            var avi = BuildSyntheticCinepakAvi();
            var movie = AviCinepakMovie.TryLoad(avi);
            Assert.IsNotNull(movie);
            Assert.AreEqual(8, movie.Width);
            Assert.AreEqual(8, movie.Height);
            Assert.AreEqual(2, movie.FrameCount);
            Assert.AreEqual(20.0, movie.Fps, 1e-3);
            Assert.IsTrue(movie.HasAudio);
            Assert.AreEqual((ushort)1, movie.AudioFormatTag);
            Assert.AreEqual((ushort)2, movie.AudioChannels);
            Assert.AreEqual(48000, movie.AudioSampleRate);
            Assert.AreEqual((ushort)16, movie.AudioBitsPerSample);
            Assert.AreEqual(8, movie.AudioData.Length);

            // Frame 0: strip 0 (y=0..4) filled with bright red (Y=100, U=0, V=70 -> R=240, G=30, B=100),
            // strip 1 (y=4..8, relative y1=0,y2=4, id 0x1100 inheriting codebook) filled with V1 index 0 as well.
            var f0 = movie.DecodeFrame(0);
            Assert.AreEqual(240, f0[0]);
            Assert.AreEqual(30, f0[1]);
            Assert.AreEqual(100, f0[2]);
            Assert.AreEqual(255, f0[3]);

            var strip1Pixel = (4 * 8 + 0) * 4;
            Assert.AreEqual(240, f0[strip1Pixel]);
            Assert.AreEqual(30, f0[strip1Pixel + 1]);
            Assert.AreEqual(100, f0[strip1Pixel + 2]);

            // Frame 1: interframe updates only right 4x4 block of strip 0 (x=4..8, y=0..4) to green (Y=120, U=-40, V=-40 -> R=40, G=180, B=40),
            // leaving left 4x4 block untouched.
            var f1 = movie.DecodeFrame(1);
            Assert.AreEqual(240, f1[0], "Skipped inter-block must retain previous frame pixel.");
            var rightBlock = (0 * 8 + 4) * 4;
            Assert.AreEqual(40, f1[rightBlock]);
            Assert.AreEqual(180, f1[rightBlock + 1]);
            Assert.AreEqual(40, f1[rightBlock + 2]);
            Assert.AreEqual(255, f1[rightBlock + 3]);
        }

        [TestMethod]
        public void RetailTurbineLogoAvi_DecodesAllStripsAndAudioWhenPresent()
        {
            var path = @"D:\Games\Asheron's Call\turbine_logo_ac.avi";
            if (!File.Exists(path))
                Assert.Inconclusive("turbine_logo_ac.avi not present on disk.");

            var movie = AviCinepakMovie.TryLoad(path);
            Assert.IsNotNull(movie);
            Assert.AreEqual(640, movie.Width);
            Assert.AreEqual(480, movie.Height);
            Assert.AreEqual(219, movie.FrameCount);
            Assert.IsTrue(movie.HasAudio);
            Assert.AreEqual((ushort)1, movie.AudioFormatTag);
            Assert.AreEqual((ushort)2, movie.AudioChannels);
            Assert.AreEqual(48000, movie.AudioSampleRate);
            Assert.AreEqual((ushort)16, movie.AudioBitsPerSample);

            // Decode midway into the logo animation and verify all 3 horizontal strips (0..159, 160..319, 320..479) contain non-black RGB pixels.
            var rgba = movie.DecodeFrame(100);
            Assert.AreEqual(640 * 480 * 4, rgba.Length);
            for (var strip = 0; strip < 3; strip++)
            {
                var nonBlack = 0;
                var yStart = strip * 160;
                var yEnd = yStart + 160;
                for (var y = yStart; y < yEnd; y++)
                    for (var x = 0; x < 640; x++)
                    {
                        var o = (y * 640 + x) * 4;
                        if (rgba[o] > 8 || rgba[o + 1] > 8 || rgba[o + 2] > 8)
                            nonBlack++;
                    }
                Assert.IsTrue(nonBlack > 1000, $"Expected visible logo pixels in strip {strip}, found {nonBlack}.");
            }
        }

        private static byte[] BuildSyntheticCinepakAvi()
        {
            // Frame 0 (keyframe, 8x8, 2 strips of 8x4)
            var v1Chunk = BuildChunkBE(0x2200, new byte[] { 100, 100, 100, 100, 0, 70 });
            var v1Vecs = BuildChunkBE(0x3200, new byte[] { 0, 0 }); // 2 blocks (8px wide / 4)
            var strip0 = BuildStripBE(0x1000, 0, 0, 4, 8, Concat(v1Chunk, v1Vecs));
            var strip1 = BuildStripBE(0x1100, 0, 0, 4, 8, v1Vecs); // relative y1=0,y2=4; inherits strip0 V1 codebook
            var frame0 = BuildCinepakFrame(flags: 0x00, width: 8, height: 8, strip0, strip1);

            // Frame 1 (interframe): update V1 entry 1 via partial codebook 0x2300, skip block 0, paint block 1 with V1 entry 1.
            var partialMask = new byte[4 + 6];
            BinaryPrimitives.WriteUInt32BigEndian(partialMask, 0x40000000u); // bit 30 => entry 1
            partialMask[4] = 120;
            partialMask[5] = 120;
            partialMask[6] = 120;
            partialMask[7] = 120;
            partialMask[8] = unchecked((byte)(sbyte)-40);
            partialMask[9] = unchecked((byte)(sbyte)-40);
            var v1Partial = BuildChunkBE(0x2300, partialMask);

            // Inter vectors 0x3100: block 0 bit=0 (skip), block 1 bit=1 (coded), next bit=0 (V1) => 0b0100_0000... = 0x40000000, followed by V1 index 1.
            var interPayload = new byte[5];
            BinaryPrimitives.WriteUInt32BigEndian(interPayload, 0x40000000u);
            interPayload[4] = 1;
            var interVecs = BuildChunkBE(0x3100, interPayload);
            var strip0Inter = BuildStripBE(0x1100, 0, 0, 4, 8, Concat(v1Partial, interVecs));
            var frame1 = BuildCinepakFrame(flags: 0x01, width: 8, height: 8, strip0Inter);

            var avih = new byte[56];
            BinaryPrimitives.WriteUInt32LittleEndian(avih.AsSpan(0, 4), 50000u); // 20 fps
            BinaryPrimitives.WriteUInt32LittleEndian(avih.AsSpan(16, 4), 2u);
            BinaryPrimitives.WriteUInt32LittleEndian(avih.AsSpan(24, 4), 2u);
            BinaryPrimitives.WriteUInt32LittleEndian(avih.AsSpan(32, 4), 8u);
            BinaryPrimitives.WriteUInt32LittleEndian(avih.AsSpan(36, 4), 8u);

            var vStrh = new byte[56];
            Encoding.ASCII.GetBytes("vids").CopyTo(vStrh, 0);
            Encoding.ASCII.GetBytes("cvid").CopyTo(vStrh, 4);
            BinaryPrimitives.WriteUInt32LittleEndian(vStrh.AsSpan(20, 4), 1u);
            BinaryPrimitives.WriteUInt32LittleEndian(vStrh.AsSpan(24, 4), 20u);

            var vStrf = new byte[40];
            BinaryPrimitives.WriteUInt32LittleEndian(vStrf.AsSpan(0, 4), 40u);
            BinaryPrimitives.WriteInt32LittleEndian(vStrf.AsSpan(4, 4), 8);
            BinaryPrimitives.WriteInt32LittleEndian(vStrf.AsSpan(8, 4), 8);
            BinaryPrimitives.WriteUInt16LittleEndian(vStrf.AsSpan(12, 2), 1);
            BinaryPrimitives.WriteUInt16LittleEndian(vStrf.AsSpan(14, 2), 24);
            Encoding.ASCII.GetBytes("cvid").CopyTo(vStrf, 16);

            var aStrh = new byte[56];
            Encoding.ASCII.GetBytes("auds").CopyTo(aStrh, 0);

            var aStrf = new byte[16];
            BinaryPrimitives.WriteUInt16LittleEndian(aStrf.AsSpan(0, 2), 1); // PCM
            BinaryPrimitives.WriteUInt16LittleEndian(aStrf.AsSpan(2, 2), 2); // stereo
            BinaryPrimitives.WriteUInt32LittleEndian(aStrf.AsSpan(4, 4), 48000u);
            BinaryPrimitives.WriteUInt16LittleEndian(aStrf.AsSpan(14, 2), 16);

            var vStrl = BuildList("strl", Concat(BuildRiffChunk("strh", vStrh), BuildRiffChunk("strf", vStrf)));
            var aStrl = BuildList("strl", Concat(BuildRiffChunk("strh", aStrh), BuildRiffChunk("strf", aStrf)));
            var hdrl = BuildList("hdrl", Concat(BuildRiffChunk("avih", avih), vStrl, aStrl));
            var movi = BuildList("movi", Concat(
                BuildRiffChunk("01wb", new byte[] { 1, 2, 3, 4, 5, 6, 7, 8 }),
                BuildRiffChunk("00dc", frame0),
                BuildRiffChunk("00dc", frame1)));

            return BuildRiff("AVI ", Concat(hdrl, movi));
        }

        private static byte[] BuildCinepakFrame(byte flags, ushort width, ushort height, params byte[][] strips)
        {
            var body = Concat(strips);
            var totalLen = 10 + body.Length;
            var buf = new byte[totalLen];
            buf[0] = flags;
            buf[1] = (byte)((totalLen >> 16) & 0xFF);
            buf[2] = (byte)((totalLen >> 8) & 0xFF);
            buf[3] = (byte)(totalLen & 0xFF);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(4, 2), width);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(6, 2), height);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(8, 2), (ushort)strips.Length);
            Buffer.BlockCopy(body, 0, buf, 10, body.Length);
            return buf;
        }

        private static byte[] BuildStripBE(ushort id, ushort y1, ushort x1, ushort y2, ushort x2, byte[] chunks)
        {
            var buf = new byte[12 + chunks.Length];
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), id);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2, 2), (ushort)buf.Length);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(4, 2), y1);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(6, 2), x1);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(8, 2), y2);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(10, 2), x2);
            Buffer.BlockCopy(chunks, 0, buf, 12, chunks.Length);
            return buf;
        }

        private static byte[] BuildChunkBE(ushort id, byte[] payload)
        {
            var buf = new byte[4 + payload.Length];
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(0, 2), id);
            BinaryPrimitives.WriteUInt16BigEndian(buf.AsSpan(2, 2), (ushort)buf.Length);
            Buffer.BlockCopy(payload, 0, buf, 4, payload.Length);
            return buf;
        }

        private static byte[] BuildRiff(string formType, byte[] body)
        {
            var buf = new byte[12 + body.Length];
            Encoding.ASCII.GetBytes("RIFF").CopyTo(buf, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), (uint)(4 + body.Length));
            Encoding.ASCII.GetBytes(formType).CopyTo(buf, 8);
            Buffer.BlockCopy(body, 0, buf, 12, body.Length);
            return buf;
        }

        private static byte[] BuildList(string listType, byte[] body)
        {
            var buf = new byte[12 + body.Length];
            Encoding.ASCII.GetBytes("LIST").CopyTo(buf, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), (uint)(4 + body.Length));
            Encoding.ASCII.GetBytes(listType).CopyTo(buf, 8);
            Buffer.BlockCopy(body, 0, buf, 12, body.Length);
            return buf;
        }

        private static byte[] BuildRiffChunk(string fourCc, byte[] payload)
        {
            var pad = payload.Length & 1;
            var buf = new byte[8 + payload.Length + pad];
            Encoding.ASCII.GetBytes(fourCc).CopyTo(buf, 0);
            BinaryPrimitives.WriteUInt32LittleEndian(buf.AsSpan(4, 4), (uint)payload.Length);
            Buffer.BlockCopy(payload, 0, buf, 8, payload.Length);
            return buf;
        }

        private static byte[] Concat(params byte[][] parts)
        {
            var len = 0;
            foreach (var p in parts)
                len += p.Length;
            var dst = new byte[len];
            var o = 0;
            foreach (var p in parts)
            {
                Buffer.BlockCopy(p, 0, dst, o, p.Length);
                o += p.Length;
            }
            return dst;
        }
    }
}
