using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Web.Script.Serialization;

namespace Dream15Studio
{
    public class NarrationSeg
    {
        public string id { get; set; }
        public string wav { get; set; }
        public double offset { get; set; }
        public double dur { get; set; }
        public string text { get; set; }
    }

    public class ShotCfg
    {
        public int shot { get; set; }
        public double start { get; set; }
        public double dur { get; set; }
        public double impactOffset { get; set; }
        public double blackOffset { get; set; }
        public List<NarrationSeg> narrations { get; set; }
    }

    public class TimingManifest
    {
        public string engine { get; set; }
        public int sampleRate { get; set; }
        public int fps { get; set; }
        public double totalShotDur { get; set; }
        public double endCardDur { get; set; }
        public double totalDur { get; set; }
        public List<ShotCfg> shots { get; set; }
    }

    public class SubCue
    {
        public double t0;
        public double t1;
        public string text;
    }

    public class ButterflyP
    {
        public double tStart;
        public double depth;
        public double x0, y0, vx, vy, ampY, freqY, phase, rotBias;
        public int flapPhase, flapSpeed;
        public bool flipX;
    }

    class Program
    {
        const int W = 960;
        const int H = 720;
        const int FPS = 24;
        const int SR = 44100;

        static string RootDir = @"D:\景玮\经纬宇宙\梦1_5";
        static Dictionary<string, Bitmap> imgCache = new Dictionary<string, Bitmap>();
        static Dictionary<string, Bitmap> spriteCache = new Dictionary<string, Bitmap>();

        static Bitmap LoadFit43(string relPath)
        {
            Bitmap res;
            if (imgCache.TryGetValue(relPath, out res)) return res;
            string full = Path.Combine(RootDir, relPath);
            using (var orig = new Bitmap(full))
            {
                double tr = (double)W / H;
                double sr = (double)orig.Width / orig.Height;
                Rectangle crop;
                if (sr > tr)
                {
                    int nw = (int)(orig.Height * tr);
                    int x0 = (orig.Width - nw) / 2;
                    crop = new Rectangle(x0, 0, nw, orig.Height);
                }
                else
                {
                    int nh = (int)(orig.Width / tr);
                    int y0 = (orig.Height - nh) / 2;
                    crop = new Rectangle(0, y0, orig.Width, nh);
                }
                res = new Bitmap(W, H, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(res))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(orig, new Rectangle(0, 0, W, H), crop, GraphicsUnit.Pixel);
                }
            }
            imgCache[relPath] = res;
            return res;
        }

        static Bitmap LoadRawSprite(string relPath)
        {
            Bitmap res;
            if (spriteCache.TryGetValue(relPath, out res)) return res;
            string full = Path.Combine(RootDir, relPath);
            using (var orig = new Bitmap(full))
            {
                res = new Bitmap(orig.Width, orig.Height, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(res))
                    g.DrawImage(orig, 0, 0, orig.Width, orig.Height);
            }
            spriteCache[relPath] = res;
            return res;
        }

        static Bitmap ExtractCharCutout(string relPath, double cropFracW)
        {
            string key = "cut:" + relPath + ":" + cropFracW.ToString("F2");
            Bitmap cached;
            if (spriteCache.TryGetValue(key, out cached)) return cached;

            string full = Path.Combine(RootDir, relPath);
            using (var orig = new Bitmap(full))
            {
                int cw = (int)(orig.Width * cropFracW);
                int ch = orig.Height;
                var bmp = new Bitmap(cw, ch, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(bmp))
                    g.DrawImage(orig, new Rectangle(0, 0, cw, ch), new Rectangle(0, 0, cw, ch), GraphicsUnit.Pixel);

                Rectangle rect = new Rectangle(0, 0, cw, ch);
                BitmapData bd = bmp.LockBits(rect, ImageLockMode.ReadWrite, PixelFormat.Format32bppArgb);
                int bytes = Math.Abs(bd.Stride) * ch;
                byte[] buf = new byte[bytes];
                Marshal.Copy(bd.Scan0, buf, 0, bytes);

                byte bgB = buf[2 * bd.Stride + 2 * 4];
                byte bgG = buf[2 * bd.Stride + 2 * 4 + 1];
                byte bgR = buf[2 * bd.Stride + 2 * 4 + 2];

                bool[] visited = new bool[cw * ch];
                Queue<int> q = new Queue<int>();

                Func<int, int, bool> isBg = (px, py) =>
                {
                    int p = py * bd.Stride + px * 4;
                    int d = Math.Abs(buf[p] - bgB) + Math.Abs(buf[p + 1] - bgG) + Math.Abs(buf[p + 2] - bgR);
                    return d < 46;
                };

                for (int x = 0; x < cw; x++)
                {
                    if (isBg(x, 0)) { visited[x] = true; q.Enqueue(x); }
                    int bot = (ch - 1) * cw + x;
                    if (!visited[bot] && isBg(x, ch - 1)) { visited[bot] = true; q.Enqueue(bot); }
                }
                for (int y = 0; y < ch; y++)
                {
                    int l = y * cw;
                    if (!visited[l] && isBg(0, y)) { visited[l] = true; q.Enqueue(l); }
                    int r = y * cw + (cw - 1);
                    if (!visited[r] && isBg(cw - 1, y)) { visited[r] = true; q.Enqueue(r); }
                }

                int[] dx = { -1, 1, 0, 0 };
                int[] dy = { 0, 0, -1, 1 };
                while (q.Count > 0)
                {
                    int cur = q.Dequeue();
                    int cx = cur % cw;
                    int cy = cur / cw;
                    buf[cy * bd.Stride + cx * 4 + 3] = 0;
                    for (int d = 0; d < 4; d++)
                    {
                        int nx = cx + dx[d], ny = cy + dy[d];
                        if (nx >= 0 && nx < cw && ny >= 0 && ny < ch)
                        {
                            int ni = ny * cw + nx;
                            if (!visited[ni] && isBg(nx, ny))
                            {
                                visited[ni] = true;
                                q.Enqueue(ni);
                            }
                        }
                    }
                }

                int minX = cw, maxX = -1, minY = ch, maxY = -1;
                for (int y = 0; y < ch; y++)
                {
                    for (int x = 0; x < cw; x++)
                    {
                        if (buf[y * bd.Stride + x * 4 + 3] > 20)
                        {
                            if (x < minX) minX = x;
                            if (x > maxX) maxX = x;
                            if (y < minY) minY = y;
                            if (y > maxY) maxY = y;
                        }
                    }
                }

                Marshal.Copy(buf, 0, bd.Scan0, bytes);
                bmp.UnlockBits(bd);

                if (maxX <= minX || maxY <= minY)
                {
                    spriteCache[key] = bmp;
                    return bmp;
                }
                int pad = 4;
                int rx = Math.Max(0, minX - pad);
                int ry = Math.Max(0, minY - pad);
                int rw = Math.Min(cw - rx, maxX - minX + 1 + pad * 2);
                int rh = Math.Min(ch - ry, maxY - minY + 1 + pad * 2);
                var cropped = new Bitmap(rw, rh, PixelFormat.Format32bppArgb);
                using (var g = Graphics.FromImage(cropped))
                    g.DrawImage(bmp, new Rectangle(0, 0, rw, rh), new Rectangle(rx, ry, rw, rh), GraphicsUnit.Pixel);
                bmp.Dispose();
                spriteCache[key] = cropped;
                return cropped;
            }
        }

        static Bitmap[] LoadCelSeq(string dirRel, int count)
        {
            var arr = new Bitmap[count];
            for (int i = 0; i < count; i++)
                arr[i] = LoadRawSprite(Path.Combine(dirRel, "frame_" + (i + 1) + ".png"));
            return arr;
        }

        static float[] ReadWavMonoOrStereo(string wavPath, out int channels)
        {
            channels = 2;
            byte[] raw = File.ReadAllBytes(wavPath);
            int pos = 12;
            int dataOffset = 44;
            int dataLen = raw.Length - 44;
            while (pos + 8 <= raw.Length)
            {
                string cid = Encoding.ASCII.GetString(raw, pos, 4);
                int csize = BitConverter.ToInt32(raw, pos + 4);
                if (cid == "fmt ")
                {
                    channels = BitConverter.ToInt16(raw, pos + 10);
                }
                else if (cid == "data")
                {
                    dataOffset = pos + 8;
                    dataLen = Math.Min(csize, raw.Length - dataOffset);
                    break;
                }
                pos += 8 + csize + (csize % 2);
            }
            int sampleCount = dataLen / 2;
            float[] res = new float[sampleCount];
            for (int i = 0; i < sampleCount; i++)
                res[i] = BitConverter.ToInt16(raw, dataOffset + i * 2) / 32768.0f;
            return res;
        }

        static void WriteWavStereo(string wavPath, float[] left, float[] right)
        {
            int n = left.Length;
            using (var fs = new FileStream(wavPath, FileMode.Create, FileAccess.Write))
            using (var bw = new BinaryWriter(fs))
            {
                bw.Write(Encoding.ASCII.GetBytes("RIFF"));
                bw.Write(36 + n * 4);
                bw.Write(Encoding.ASCII.GetBytes("WAVE"));
                bw.Write(Encoding.ASCII.GetBytes("fmt "));
                bw.Write(16);
                bw.Write((short)1);
                bw.Write((short)2);
                bw.Write(SR);
                bw.Write(SR * 4);
                bw.Write((short)4);
                bw.Write((short)16);
                bw.Write(Encoding.ASCII.GetBytes("data"));
                bw.Write(n * 4);

                byte[] buf = new byte[n * 4];
                for (int i = 0; i < n; i++)
                {
                    short sl = (short)Math.Max(-32767, Math.Min(32767, (int)(left[i] * 32767.0f)));
                    short sr = (short)Math.Max(-32767, Math.Min(32767, (int)(right[i] * 32767.0f)));
                    int p = i * 4;
                    buf[p] = (byte)(sl & 0xff);
                    buf[p + 1] = (byte)((sl >> 8) & 0xff);
                    buf[p + 2] = (byte)(sr & 0xff);
                    buf[p + 3] = (byte)((sr >> 8) & 0xff);
                }
                bw.Write(buf);
            }
        }

        static void AddBell(float[] l, float[] r, double t0Sec, double gain)
        {
            int i0 = (int)(t0Sec * SR);
            double[] freqs = { 110.0, 220.4, 264.8, 331.2, 442.5, 661.0, 886.0 };
            double[] amps = { 0.42, 0.30, 0.18, 0.14, 0.11, 0.05, 0.03 };
            double[] taus = { 5.2, 4.0, 3.0, 2.4, 1.7, 1.0, 0.6 };
            int durSamples = (int)(9.0 * SR);
            for (int k = 0; k < durSamples && i0 + k < l.Length; k++)
            {
                double tb = (double)k / SR;
                double env = 1.0 - Math.Exp(-tb / 0.018);
                double sig = 0.0;
                for (int p = 0; p < freqs.Length; p++)
                {
                    double beat = 1.0 + 0.08 * Math.Sin(2.0 * Math.PI * 0.65 * tb);
                    sig += amps[p] * beat * Math.Exp(-tb / taus[p]) * Math.Sin(2.0 * Math.PI * freqs[p] * tb);
                }
                sig *= env * gain;
                l[i0 + k] += (float)(sig * 0.96);
                r[i0 + k] += (float)(sig * 1.04);
            }
        }

        static void AddGuqinNote(float[] l, float[] r, double t0Sec, double freq, double amp, double decay, double pan)
        {
            int idx0 = (int)(t0Sec * SR);
            int dur = Math.Min(l.Length - idx0, (int)(decay * 2.2 * SR));
            if (dur <= 0) return;
            double[] sig = new double[dur];
            double phase = 0.0;
            for (int k = 0; k < dur; k++)
            {
                double tn = (double)k / SR;
                double glide = freq * (1.0 - 0.012 * Math.Exp(-tn / 0.07));
                phase += 2.0 * Math.PI * glide / SR;
                double env = (1.0 - Math.Exp(-tn / 0.012)) * Math.Exp(-tn / decay);
                sig[k] = (
                    1.00 * Math.Sin(phase) +
                    0.36 * Math.Exp(-tn / (decay * 0.55)) * Math.Sin(2.0 * phase) +
                    0.14 * Math.Exp(-tn / (decay * 0.32)) * Math.Sin(3.0 * phase) +
                    0.05 * Math.Exp(-tn / (decay * 0.18)) * Math.Sin(4.0 * phase)
                ) * env * amp;
            }
            int d1 = (int)(0.145 * SR);
            int d2 = (int)(0.295 * SR);
            for (int k = 0; k < dur; k++)
            {
                double e1 = k >= d1 ? sig[k - d1] * 0.22 : 0.0;
                double e2 = k >= d2 ? sig[k - d2] * 0.11 : 0.0;
                l[idx0 + k] += (float)(sig[k] * (1.0 - pan * 0.45) + e1 * 0.7 + e2 * 0.9);
                r[idx0 + k] += (float)(sig[k] * (0.55 + pan * 0.45) + e1 * 0.9 + e2 * 0.7);
            }
        }

        static void AddPulseImpact(float[] l, float[] r, double tSec, double fStart, double fEnd, double durSec, double gain)
        {
            int i0 = (int)(tSec * SR);
            int cnt = (int)(durSec * SR);
            double ph = 0.0;
            for (int k = 0; k < cnt && i0 + k < l.Length; k++)
            {
                double p = (double)k / cnt;
                double f = fStart + (fEnd - fStart) * p;
                ph += 2.0 * Math.PI * f / SR;
                double env = Math.Sin(Math.PI * Math.Min(1.0, p * 4.0)) * Math.Exp(-p * 4.5);
                float v = (float)(Math.Sin(ph) * env * gain);
                l[i0 + k] += v;
                r[i0 + k] += v;
            }
        }

        static void BuildFullAudio(TimingManifest mf, string outWav)
        {
            Console.WriteLine("Synthesizing full film soundtrack + 22-shot narration mix...");
            int totalSamples = (int)Math.Ceiling(mf.totalDur * SR);
            float[] voiceL = new float[totalSamples];
            float[] voiceR = new float[totalSamples];
            float[] envDuck = new float[totalSamples];
            float[] ambL = new float[totalSamples];
            float[] ambR = new float[totalSamples];

            // 1. 叠加全片旁白干声
            foreach (var s in mf.shots)
            {
                foreach (var n in s.narrations)
                {
                    if (!File.Exists(n.wav)) continue;
                    int ch;
                    float[] w = ReadWavMonoOrStereo(n.wav, out ch);
                    int i0 = (int)((s.start + n.offset) * SR);
                    int frames = ch == 2 ? w.Length / 2 : w.Length;
                    for (int k = 0; k < frames && i0 + k < totalSamples; k++)
                    {
                        float vl = ch == 2 ? w[k * 2] : w[k];
                        float vr = ch == 2 ? w[k * 2 + 1] : w[k];
                        voiceL[i0 + k] += vl * 1.15f;
                        voiceR[i0 + k] += vr * 1.15f;
                        float mag = Math.Max(Math.Abs(vl), Math.Abs(vr));
                        if (mag > envDuck[i0 + k]) envDuck[i0 + k] = mag;
                    }
                }
            }

            // 平滑旁白闪避包络
            float smooth = 0f;
            for (int i = 0; i < totalSamples; i++)
            {
                smooth = envDuck[i] > smooth ? smooth * 0.99f + envDuck[i] * 0.01f : smooth * 0.9994f;
                envDuck[i] = Math.Min(1.0f, smooth * 3.0f);
            }

            // 2. 合成老电影空气底噪 & 各幕自然环境风/低频底色
            var rng = new Random(1981);
            double lp1 = 0, lp2 = 0;
            var shot13 = mf.shots[12];
            double s13SilStart = shot13.start + shot13.dur - 2.15;
            double s13SilEnd = shot13.start + shot13.dur;

            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / SR;
                double w = rng.NextDouble() * 2.0 - 1.0;
                lp1 = lp1 * 0.94 + w * 0.06;
                lp2 = lp2 * 0.985 + w * 0.015;

                // 基础老胶片空气感
                double room = lp1 * 0.018;

                // 分幕风声氛围
                int curShot = 23;
                foreach (var sc in mf.shots)
                {
                    if (t >= sc.start && t < sc.start + sc.dur) { curShot = sc.shot; break; }
                }

                double wind = 0;
                if (curShot == 1 || curShot == 4 || curShot == 5)
                    wind = lp2 * (0.045 + 0.02 * Math.Sin(t * 0.7));
                else if (curShot == 9 || curShot == 10 || curShot == 15)
                    wind = lp2 * (0.11 + 0.04 * Math.Sin(t * 0.9));
                else if (curShot == 11 || curShot == 14 || curShot == 20)
                    wind = lp2 * 0.035;
                else if (curShot == 13)
                    wind = lp2 * 0.05 * Math.Max(0.0, 1.0 - (t - shot13.start) / (shot13.dur - 2.2));
                else if (curShot == 2)
                {
                    // 轻微夏蝉颤音
                    double cicada = Math.Sin(2.0 * Math.PI * 3650.0 * t) * (0.5 + 0.5 * Math.Sin(2.0 * Math.PI * 14.0 * t));
                    wind = lp1 * 0.02 + cicada * 0.008;
                }

                ambL[i] = (float)(room + wind);
                ambR[i] = (float)(room * 0.95 + wind * 1.04);
            }

            // 3. 逐镜关键动作/情节音效
            // 镜01：整齐沉闷集体脚步脉冲
            var s01 = mf.shots[0];
            for (double dt = 0.4; dt < s01.dur - 0.5; dt += 0.68)
                AddPulseImpact(ambL, ambR, s01.start + dt, 125, 65, 0.14, 0.09);

            // 镜02：吸管碰杯轻响
            var s02 = mf.shots[1];
            AddPulseImpact(ambL, ambR, s02.start + 1.8, 2200, 2100, 0.08, 0.05);
            AddPulseImpact(ambL, ambR, s02.start + 4.4, 2400, 2250, 0.07, 0.04);

            // 镜03：加速奔跑脚步
            var s03 = mf.shots[2];
            for (double dt = 4.5; dt < s03.dur - 0.2; dt += 0.24)
                AddPulseImpact(ambL, ambR, s03.start + dt, 180, 80, 0.11, 0.14);

            // 镜04：末尾铁门落锁重响
            var s04 = mf.shots[3];
            AddPulseImpact(ambL, ambR, s04.start + s04.dur - 1.1, 140, 42, 0.35, 0.28);

            // 镜05：三次拍手脉冲
            var s05 = mf.shots[4];
            AddPulseImpact(ambL, ambR, s05.start + s05.dur * 0.35, 950, 320, 0.10, 0.16);
            AddPulseImpact(ambL, ambR, s05.start + s05.dur * 0.58, 920, 300, 0.10, 0.11);
            AddPulseImpact(ambL, ambR, s05.start + s05.dur * 0.78, 880, 280, 0.10, 0.07);

            // 镜06：木棍闷敲回响
            var s06 = mf.shots[5];
            AddPulseImpact(ambL, ambR, s06.start + 4.5, 160, 58, 0.24, 0.22);
            AddPulseImpact(ambL, ambR, s06.start + 7.2, 155, 55, 0.24, 0.18);

            // 镜07：深夜浴室缓慢水滴声
            var s07 = mf.shots[6];
            for (double dt = 0.8; dt < s07.dur - 0.5; dt += 1.45)
                AddPulseImpact(ambL, ambR, s07.start + dt, 780, 1420, 0.09, 0.11);

            // 镜08：破门巨响 + 沉闷一击 + 0.85秒尖细耳鸣
            var s08 = mf.shots[7];
            AddPulseImpact(ambL, ambR, s08.start + 0.4, 150, 38, 0.42, 0.36);
            AddPulseImpact(ambL, ambR, s08.start + s08.impactOffset, 220, 48, 0.32, 0.45);
            int earI0 = (int)((s08.start + s08.blackOffset) * SR);
            int earLen = (int)(0.95 * SR);
            for (int k = 0; k < earLen && earI0 + k < totalSamples; k++)
            {
                double p = (double)k / earLen;
                double env = Math.Sin(Math.PI * Math.Min(1.0, p * 6.0)) * Math.Exp(-p * 3.0);
                float ring = (float)(Math.Sin(2.0 * Math.PI * 3950.0 * ((double)k / SR)) * env * 0.14);
                ambL[earI0 + k] += ring;
                ambR[earI0 + k] += ring;
            }

            // 镜09：关车门闷响
            var s09 = mf.shots[8];
            AddPulseImpact(ambL, ambR, s09.start + s09.dur * 0.72, 130, 40, 0.28, 0.26);

            // 镜12：落水闷响
            var s12 = mf.shots[11];
            AddPulseImpact(ambL, ambR, s12.start + s12.dur - 1.1, 240, 52, 0.45, 0.32);

            // 镜14：黑大鸟巨翼破空呼啸（在镜13 2秒绝对静音之后瞬间炸开）
            var s14 = mf.shots[13];
            AddPulseImpact(ambL, ambR, s14.start + 0.02, 290, 62, 0.75, 0.42);
            AddPulseImpact(ambL, ambR, s14.start + 1.10, 210, 55, 0.55, 0.25);

            // 镜16：外人黑化压迫低频嗡鸣
            var s16 = mf.shots[15];
            int b16_0 = (int)((s16.start + s16.dur * 0.48) * SR);
            int b16_len = (int)((s16.dur * 0.52) * SR);
            for (int k = 0; k < b16_len && b16_0 + k < totalSamples; k++)
            {
                double tk = (double)k / SR;
                double env = Math.Min(1.0, tk / 0.15) * (1.0 - Math.Max(0.0, (double)k / b16_len - 0.85) / 0.15);
                double drone = (Math.Sin(2.0 * Math.PI * 64.0 * tk) + 0.6 * Math.Sin(2.0 * Math.PI * 97.0 * tk)) * env * 0.18;
                ambL[b16_0 + k] += (float)drone;
                ambR[b16_0 + k] += (float)drone;
            }

            // 镜17：下坠呼啸风扫频 + 落地重响
            var s17 = mf.shots[16];
            AddPulseImpact(ambL, ambR, s17.start + 0.6, 520, 120, 2.2, 0.16);
            AddPulseImpact(ambL, ambR, s17.start + s17.dur - 1.5, 160, 44, 0.35, 0.30);

            // 镜18：越来越急的双拍心跳
            var s18 = mf.shots[17];
            for (double dt = 0.8; dt < s18.dur - 0.4; dt += 0.82)
            {
                AddPulseImpact(ambL, ambR, s18.start + dt, 78, 38, 0.16, 0.24);
                AddPulseImpact(ambL, ambR, s18.start + dt + 0.22, 68, 35, 0.18, 0.18);
            }

            // 镜19：浑厚古寺大铜钟一响切净噪音
            var s19 = mf.shots[18];
            AddBell(ambL, ambR, s19.start + 2.2, 0.38);

            // 镜21-22 + 片尾卡：空灵五声音阶古琴泛音旋律
            var s21 = mf.shots[20];
            var s22 = mf.shots[21];
            double g0 = s21.start + s21.dur * 0.55;
            double[] freqs = { 293.66, 329.63, 220.00, 440.00, 523.25, 587.33, 659.25, 440.00, 293.66 };
            double[] pans  = { 0.42,   0.58,   0.48,   0.35,   0.65,   0.40,   0.62,   0.50,   0.50 };
            for (int m = 0; m < 14; m++)
            {
                double nt = g0 + m * 2.15;
                if (nt > mf.totalDur - 1.8) break;
                AddGuqinNote(ambL, ambR, nt, freqs[m % freqs.Length], 0.19, 3.1, pans[m % pans.Length]);
            }

            // 严格执行镜13末尾2.15秒绝对静音
            int silStartIdx = (int)(s13SilStart * SR);
            int silEndIdx = Math.Min(totalSamples, (int)(s13SilEnd * SR));
            for (int i = silStartIdx; i < silEndIdx; i++)
            {
                ambL[i] = 0f;
                ambR[i] = 0f;
            }

            // 混音与柔限幅
            float[] mixL = new float[totalSamples];
            float[] mixR = new float[totalSamples];
            for (int i = 0; i < totalSamples; i++)
            {
                double t = (double)i / SR;
                float duck = 1.0f - 0.52f * envDuck[i];
                double masterFade = Math.Min(1.0, t / 0.2) * Math.Min(1.0, (mf.totalDur - t) / 1.4);
                double l = (voiceL[i] + ambL[i] * duck) * masterFade;
                double r = (voiceR[i] + ambR[i] * duck) * masterFade;
                mixL[i] = (float)(Math.Tanh(l * 1.1) * 0.90);
                mixR[i] = (float)(Math.Tanh(r * 1.1) * 0.90);
            }
            WriteWavStereo(outWav, mixL, mixR);
            Console.WriteLine("Audio saved: " + outWav);
        }

        static List<SubCue> BuildSubtitleCues(TimingManifest mf)
        {
            var cues = new List<SubCue>();
            foreach (var s in mf.shots)
            {
                foreach (var n in s.narrations)
                {
                    var parts = new List<string>();
                    var cur = new StringBuilder();
                    foreach (char ch in n.text)
                    {
                        cur.Append(ch);
                        if ((ch == '。' || ch == '！' || ch == '？' || ch == '，' || ch == '：') && cur.Length >= 8)
                        {
                            parts.Add(cur.ToString().TrimEnd('，', '。'));
                            cur.Clear();
                        }
                        else if (cur.Length >= 21)
                        {
                            parts.Add(cur.ToString());
                            cur.Clear();
                        }
                    }
                    if (cur.Length > 0) parts.Add(cur.ToString().TrimEnd('。'));

                    int totalChars = 0;
                    foreach (var p in parts) totalChars += Math.Max(1, p.Length);
                    double tCursor = s.start + n.offset;
                    foreach (var p in parts)
                    {
                        double segDur = n.dur * ((double)Math.Max(1, p.Length) / totalChars);
                        cues.Add(new SubCue { t0 = tCursor, t1 = tCursor + segDur, text = p });
                        tCursor += segDur;
                    }
                }
            }
            return cues;
        }

        static void DrawZoomPan(Graphics g, Bitmap bmp, double scale, double dx, double dy)
        {
            double nw = W * scale;
            double nh = H * scale;
            double x0 = (W - nw) / 2.0 - dx;
            double y0 = (H - nh) / 2.0 - dy;
            g.DrawImage(bmp, (float)x0, (float)y0, (float)nw, (float)nh);
        }

        static void DrawSprite(Graphics g, Bitmap spr, double cx, double cy, double targetH, bool flipX = false, float alpha = 1.0f)
        {
            double scale = targetH / spr.Height;
            double tw = spr.Width * scale;
            double th = targetH;
            var state = g.Save();
            g.TranslateTransform((float)cx, (float)cy);
            if (flipX) g.ScaleTransform(-1f, 1f);

            if (alpha < 0.99f)
            {
                var cm = new ColorMatrix();
                cm.Matrix33 = alpha;
                var ia = new ImageAttributes();
                ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
                g.DrawImage(spr, new Rectangle((int)(-tw / 2), (int)(-th / 2), (int)tw, (int)th),
                    0, 0, spr.Width, spr.Height, GraphicsUnit.Pixel, ia);
            }
            else
            {
                g.DrawImage(spr, (float)(-tw / 2), (float)(-th / 2), (float)tw, (float)th);
            }
            g.Restore(state);
        }

        static void DrawSepiaFlashback(Graphics g, Bitmap bmp, float alpha)
        {
            if (alpha <= 0.01f) return;
            var cm = new ColorMatrix(new float[][] {
                new float[] {0.35f, 0.30f, 0.25f, 0, 0},
                new float[] {0.62f, 0.54f, 0.45f, 0, 0},
                new float[] {0.11f, 0.09f, 0.07f, 0, 0},
                new float[] {0,     0,     0,     alpha, 0},
                new float[] {0,     0,     0,     0, 1}
            });
            var ia = new ImageAttributes();
            ia.SetColorMatrix(cm, ColorMatrixFlag.Default, ColorAdjustType.Bitmap);
            g.DrawImage(bmp, new Rectangle(0, 0, W, H), 0, 0, bmp.Width, bmp.Height, GraphicsUnit.Pixel, ia);
        }

        static void DrawSubtitle(Graphics g, Font fnt, string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            var sz = g.MeasureString(text, fnt);
            float x = (W - sz.Width) / 2.0f;
            float y = H - 44.0f - sz.Height;
            using (var darkBr = new SolidBrush(Color.FromArgb(16, 14, 12)))
            using (var mainBr = new SolidBrush(Color.FromArgb(240, 234, 218)))
            {
                for (int dx = -2; dx <= 2; dx++)
                    for (int dy = -2; dy <= 2; dy++)
                        if (dx * dx + dy * dy <= 5)
                            g.DrawString(text, fnt, darkBr, x + dx, y + dy);
                g.DrawString(text, fnt, mainBr, x, y);
            }
        }

        static List<ButterflyP> MakeButterflies()
        {
            var rng = new Random(8088);
            var list = new List<ButterflyP>();
            double ox = W * 0.525, oy = H * 0.675;
            for (int i = 0; i < 36; i++)
            {
                double tStart = i < 4 ? (0.3 + i * 0.45) : (1.6 + rng.NextDouble() * 5.2);
                double depth = i < 4 ? (0.45 + rng.NextDouble() * 0.25) : (0.32 + rng.NextDouble() * 0.85);
                double sx = (i < 4 || rng.NextDouble() < 0.65) ? ox + (rng.NextDouble() * 140 - 70) : W * (0.68 + rng.NextDouble() * 0.35);
                double sy = (i < 4 || rng.NextDouble() < 0.65) ? oy + (rng.NextDouble() * 70 - 45) : H * (0.18 + rng.NextDouble() * 0.55);
                double vx = (rng.NextDouble() * 230 - 115) * (0.65 + 0.55 * depth);
                if (Math.Abs(vx) < 28) vx = vx >= 0 ? 45 : -45;
                double vy = (-35 - rng.NextDouble() * 65) * (0.65 + 0.55 * depth);
                list.Add(new ButterflyP
                {
                    tStart = tStart,
                    depth = depth,
                    x0 = sx,
                    y0 = sy,
                    vx = vx,
                    vy = vy,
                    ampY = (14 + rng.NextDouble() * 24) * depth,
                    freqY = 1.8 + rng.NextDouble() * 1.8,
                    phase = rng.NextDouble() * Math.PI * 2,
                    flapPhase = rng.Next(0, 6),
                    flapSpeed = rng.Next(0, 3) == 0 ? 2 : 1,
                    flipX = vx > 0,
                    rotBias = rng.NextDouble() * 28 - 14
                });
            }
            list.Sort((a, b) => a.depth.CompareTo(b.depth));
            return list;
        }

        static void RenderShotFrame(Graphics g, int shotIdx, double st, double dur, int celStep,
            Bitmap[] bfCels, List<ButterflyP> butterflies)
        {
            double p = Math.Max(0.0, Math.Min(1.0, st / dur));
            g.Clear(Color.FromArgb(14, 13, 12));

            switch (shotIdx)
            {
                case 1:
                    {
                        var bg = LoadFit43(@"03_关键原画\场景底稿\BG01_灰蒙蒙路口与远雾村口.jpg");
                        var seq = LoadCelSeq(@"05_透明赛璐珞层\切格序列\cel_01_远景学生整齐步行", 6);
                        var p1 = ExtractCharCutout(@"02_角色定妆\01_主角_前期干净版.jpg", 0.45);
                        DrawZoomPan(g, bg, 1.00 + 0.06 * p, -p * 12, -p * 8);
                        for (int k = 0; k < 5; k++)
                        {
                            double walkX = W * 0.45 + k * 24 + p * 65;
                            double walkY = H * 0.36 - k * 14 - p * 35;
                            DrawSprite(g, seq[(celStep + k) % 6], walkX, walkY, 72 - k * 5, false, 0.85f);
                        }
                        DrawSprite(g, p1, W * 0.80, H * 0.67, 360, false, 1.0f);
                        break;
                    }
                case 2:
                    {
                        if (p < 0.56)
                        {
                            double sp = p / 0.56;
                            var im = LoadFit43(@"03_关键原画\shot02_冷饮摊偷窥_01.jpg");
                            DrawZoomPan(g, im, 1.00 + 0.05 * sp, sp * 15, -sp * 5);
                        }
                        else
                        {
                            double sp = (p - 0.56) / 0.44;
                            var im = LoadFit43(@"03_关键原画\shot02_李明欣使眼色_02.jpg");
                            DrawZoomPan(g, im, 1.01 + 0.04 * sp, 0, 0);
                        }
                        break;
                    }
                case 3:
                    {
                        if (p < 0.35)
                        {
                            double sp = p / 0.35;
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG02_街边冷饮摊.jpg");
                            DrawZoomPan(g, bg, 1.08 + 0.06 * sp, sp * 20, sp * 18);
                        }
                        else
                        {
                            double sp = (p - 0.35) / 0.65;
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG03_急斜街巷横移背景.jpg");
                            var seq = LoadCelSeq(@"05_透明赛璐珞层\切格序列\cel_03_主角拉小女孩狂奔", 6);
                            double panX = (sp * 420) % 210 - 105;
                            DrawZoomPan(g, bg, 1.24, panX, Math.Sin(celStep * 1.2) * 3.0);
                            DrawSprite(g, seq[celStep % 6], W * 0.48 + (sp - 0.5) * 90, H * 0.63 + Math.Abs(Math.Sin(celStep)) * 4.0, 320);
                        }
                        break;
                    }
                case 4:
                    {
                        if (p < 0.56)
                        {
                            double sp = p / 0.56;
                            var im = LoadFit43(@"03_关键原画\shot04_死胡同拦截_01.jpg");
                            DrawZoomPan(g, im, 1.00 + 0.04 * sp, 0, 0);
                        }
                        else if (p < 0.80)
                        {
                            double sp = (p - 0.56) / 0.24;
                            var im1 = LoadFit43(@"03_关键原画\场景底稿\BG04_死胡同灰暗高墙.jpg");
                            var im2 = LoadFit43(@"03_关键原画\shot04_死墙长成大院_02.jpg");
                            DrawZoomPan(g, im1, 1.03 + 0.05 * sp, 0, 0);
                            DrawSepiaFlashback(g, im2, (float)sp);
                        }
                        else
                        {
                            double sp = (p - 0.80) / 0.20;
                            var im2 = LoadFit43(@"03_关键原画\shot04_死墙长成大院_02.jpg");
                            var im3 = LoadFit43(@"03_关键原画\场景底稿\BG05_小云家大庭院.jpg");
                            DrawZoomPan(g, im2, 1.08 - 0.08 * sp, 0, 0);
                            var cm = new ColorMatrix(); cm.Matrix33 = (float)sp;
                            var ia = new ImageAttributes(); ia.SetColorMatrix(cm);
                            g.DrawImage(im3, new Rectangle(0, 0, W, H), 0, 0, W, H, GraphicsUnit.Pixel, ia);
                        }
                        break;
                    }
                case 5:
                    {
                        var bg = LoadFit43(@"03_关键原画\场景底稿\BG05_小云家大庭院.jpg");
                        var seq = LoadCelSeq(@"05_透明赛璐珞层\切格序列\cel_05_小云家做早操人群", 6);
                        var p1 = ExtractCharCutout(@"02_角色定妆\01_主角_前期干净版.jpg", 0.45);
                        DrawZoomPan(g, bg, 1.00 + 0.02 * p, 0, 0);
                        int frameIdx = celStep % 6;
                        // 后排
                        if (p < 0.35)
                            for (int c = 0; c < 4; c++) DrawSprite(g, seq[frameIdx], W * (0.37 + c * 0.085), H * 0.62, 115);
                        // 中排
                        if (p < 0.58)
                            for (int c = 0; c < 4; c++) DrawSprite(g, seq[frameIdx], W * (0.35 + c * 0.10), H * 0.68, 138);
                        // 前排
                        if (p < 0.78)
                            for (int c = 0; c < 4; c++) DrawSprite(g, seq[frameIdx], W * (0.33 + c * 0.115), H * 0.75, 165);
                        // 东楼二层孤立主角
                        DrawSprite(g, p1, W * 0.255, H * 0.38, 102);
                        break;
                    }
                case 6:
                    {
                        if (p < 0.22)
                        {
                            double sp = p / 0.22;
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG06_药仓门缝与东楼冷墙.jpg");
                            DrawZoomPan(g, bg, 1.05 + 0.18 * sp, -sp * 65, 0);
                        }
                        else if (p < 0.66)
                        {
                            double sp = (p - 0.22) / 0.44;
                            var im = LoadFit43(@"03_关键原画\shot06_墙面黑影与假笑_01.jpg");
                            DrawZoomPan(g, im, 1.00 + 0.06 * sp, sp * 12, sp * 6);
                        }
                        else
                        {
                            double sp = (p - 0.66) / 0.34;
                            var im = LoadFit43(@"03_关键原画\shot06_衣服磨旧瞬间_02.jpg");
                            DrawZoomPan(g, im, 1.01 + 0.04 * sp, 0, 0);
                        }
                        break;
                    }
                case 7:
                    {
                        var rng = new Random(700 + celStep);
                        double jx = rng.NextDouble() * 4.5 - 2.25;
                        double jy = rng.NextDouble() * 4.5 - 2.25;
                        if (p < 0.50)
                        {
                            var im = LoadFit43(@"03_关键原画\shot07_浴室微光脸_01.jpg");
                            DrawZoomPan(g, im, 1.02 + 0.03 * (p / 0.5), jx * 0.4, jy * 0.4);
                        }
                        else
                        {
                            var im = LoadFit43(@"03_关键原画\shot07_发抖拇指发短信_02.jpg");
                            DrawZoomPan(g, im, 1.04 + 0.04 * ((p - 0.5) / 0.5), jx, jy);
                        }
                        break;
                    }
                case 8:
                    {
                        // 由主循环控制 impact / black 精准秒数，st 直接对比
                        if (st < 8.98)
                        {
                            double sp = st / 8.98;
                            var im = LoadFit43(@"03_关键原画\shot08_破门挥棍_01.jpg");
                            DrawZoomPan(g, im, 1.00 + 0.08 * sp, -sp * 10, 0);
                        }
                        else if (st < 9.28)
                        {
                            var im = LoadFit43(@"03_关键原画\shot08_棍落冲击帧_02.jpg");
                            DrawZoomPan(g, im, 1.05, (celStep % 2 == 0) ? 5 : -5, 0);
                        }
                        else
                        {
                            g.Clear(Color.FromArgb(10, 10, 10));
                        }
                        break;
                    }
                case 9:
                    {
                        var bg = LoadFit43(@"03_关键原画\场景底稿\BG09_荒山孤灯与水泥长城.jpg");
                        double scale = 2.05 - 1.05 * p;
                        double dx = -195 * (1.0 - p);
                        double dy = 70 * (1.0 - p);
                        DrawZoomPan(g, bg, scale, dx, dy);
                        if (p < 0.14)
                        {
                            int a = (int)(220 * (1.0 - p / 0.14));
                            using (var br = new SolidBrush(Color.FromArgb(a, 12, 12, 12)))
                                g.FillRectangle(br, 0, 0, W, H);
                        }
                        break;
                    }
                case 10:
                    {
                        var bg = LoadFit43(@"03_关键原画\场景底稿\BG10_昏暗泥土屋灶台大土炕.jpg");
                        var seq = LoadCelSeq(@"05_透明赛璐珞层\切格序列\cel_10_土屋压抑烟雾蒸汽", 6);
                        var gm = ExtractCharCutout(@"02_角色定妆\07_做饭的老婆婆.jpg", 0.45);
                        var p2 = ExtractCharCutout(@"02_角色定妆\02_主角_后期破旧版.jpg", 0.45);
                        DrawZoomPan(g, bg, 1.00 + 0.02 * p, 0, 0);
                        DrawSprite(g, gm, W * 0.28, H * 0.54, 210);
                        DrawSprite(g, p2, W * 0.50, H * 0.67, 175, false, 0.90f);
                        int sf = celStep % 6;
                        DrawSprite(g, seq[sf], W * 0.21, H * 0.34 - (celStep % 8) * 3, 240, false, 0.58f);
                        DrawSprite(g, seq[(sf + 2) % 6], W * 0.66, H * 0.38 - (celStep % 8) * 2, 260, true, 0.52f);
                        if (p > 0.85)
                        {
                            int wa = (int)(185 * (p - 0.85) / 0.15);
                            using (var br = new SolidBrush(Color.FromArgb(wa, 222, 224, 218)))
                                g.FillRectangle(br, 0, 0, W, H);
                        }
                        break;
                    }
                case 11:
                    {
                        var bg = LoadFit43(@"03_关键原画\场景底稿\BG11_四季共存山坡全景.jpg");
                        var fr = ExtractCharCutout(@"02_角色定妆\06_两位同龄好友.jpg", 0.96);
                        var p2 = ExtractCharCutout(@"02_角色定妆\02_主角_后期破旧版.jpg", 0.45);
                        DrawZoomPan(g, bg, 1.15, -55 + p * 110, 0);
                        DrawSprite(g, p2, W * 0.20, H * 0.72, 225);
                        DrawSprite(g, fr, W * 0.36, H * 0.73, 225);
                        break;
                    }
                case 12:
                    {
                        var seq = LoadCelSeq(@"05_透明赛璐珞层\切格序列\cel_12_踩叶踩雪踏冰水脚步", 6);
                        if (p < 0.45)
                        {
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG11_四季共存山坡全景.jpg");
                            DrawZoomPan(g, bg, 1.18, (p / 0.45) * 60, 45);
                            DrawSprite(g, seq[celStep % 3], W * 0.50, H * 0.56, 390);
                        }
                        else if (p < 0.85)
                        {
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG14_河边雪坡与苍茫群山.jpg");
                            DrawZoomPan(g, bg, 1.18, ((p - 0.45) / 0.40) * 60, 45);
                            DrawSprite(g, seq[3 + (celStep % 3)], W * 0.50, H * 0.56, 390);
                        }
                        else
                        {
                            double sp = (p - 0.85) / 0.15;
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG14_河边雪坡与苍茫群山.jpg");
                            DrawZoomPan(g, bg, 1.18 + sp * 0.15, 60, 45 + sp * 65);
                            DrawSprite(g, seq[5], W * 0.50, H * (0.56 + sp * 0.25), 390);
                        }
                        break;
                    }
                case 13:
                    {
                        var im = LoadFit43(@"03_关键原画\shot13_冰河水下托举_01.jpg");
                        DrawZoomPan(g, im, 1.01 + 0.03 * p, 0, Math.Sin(celStep * 0.45) * 4.0);
                        break;
                    }
                case 14:
                    {
                        var bg = LoadFit43(@"03_关键原画\场景底稿\BG14_河边雪坡与苍茫群山.jpg");
                        var seq = LoadCelSeq(@"05_透明赛璐珞层\切格序列\cel_14_遮天墨黑大鸟振翅", 6);
                        var p2 = ExtractCharCutout(@"02_角色定妆\02_主角_后期破旧版.jpg", 0.45);
                        DrawZoomPan(g, bg, 1.02 + 0.04 * p, 0, 0);
                        DrawSprite(g, p2, W * 0.24, H * 0.72, 175);
                        double bx = W * (0.20 + p * 0.65);
                        double by = H * (0.45 - p * 0.22);
                        double bh = p < 0.88 ? (220 - p * 80) : (220 + (p - 0.88) / 0.12 * 980);
                        DrawSprite(g, seq[celStep % 6], bx, by, bh);
                        if (p > 0.93)
                        {
                            int ba = (int)(255 * Math.Min(1.0, (p - 0.93) / 0.07));
                            using (var br = new SolidBrush(Color.FromArgb(ba, 12, 12, 12)))
                                g.FillRectangle(br, 0, 0, W, H);
                        }
                        break;
                    }
                case 15:
                    {
                        if (p < 0.25)
                        {
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG09_荒山孤灯与水泥长城.jpg");
                            DrawZoomPan(g, bg, 1.25, -80, 35);
                        }
                        else
                        {
                            double sp = (p - 0.25) / 0.75;
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG15_水泥长城远景.jpg");
                            var seq = LoadCelSeq(@"05_透明赛璐珞层\切格序列\cel_15_长城双人蹒跚攀爬", 6);
                            DrawZoomPan(g, bg, 1.02 + 0.03 * sp, 0, 0);
                            // 黑夜到清晨灰雾延时遮罩
                            if (sp < 0.85)
                            {
                                int na = (int)(175 * (1.0 - sp / 0.85));
                                using (var br = new SolidBrush(Color.FromArgb(na, 14, 22, 38)))
                                    g.FillRectangle(br, 0, 0, W, H);
                            }
                            DrawSprite(g, seq[celStep % 6], W * (0.58 - sp * 0.18), H * (0.78 - sp * 0.34), 160 - sp * 55);
                        }
                        break;
                    }
                case 16:
                    {
                        if (p < 0.48)
                        {
                            double sp = p / 0.48;
                            var im = LoadFit43(@"03_关键原画\shot16_外人求助_01.jpg");
                            DrawZoomPan(g, im, 1.00 + 0.08 * sp, sp * 20, -sp * 5);
                        }
                        else
                        {
                            double sp = (p - 0.48) / 0.52;
                            var im = LoadFit43(@"03_关键原画\shot16_外人瞬间黑化_02.jpg");
                            var rng = new Random(1600 + celStep);
                            DrawZoomPan(g, im, 1.02 + 0.12 * sp, rng.NextDouble() * 8 - 4, rng.NextDouble() * 8 - 4);
                        }
                        break;
                    }
                case 17:
                    {
                        if (p < 0.45)
                        {
                            double sp = p / 0.45;
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG15_水泥长城远景.jpg");
                            DrawZoomPan(g, bg, 1.05 + 0.18 * sp, 0, -sp * 55);
                        }
                        else
                        {
                            double sp = (p - 0.45) / 0.55;
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG18_灰暗废弃村庄街道.jpg");
                            DrawZoomPan(g, bg, 1.15 - 0.12 * sp, 0, -(1.0 - sp) * 55);
                            if (sp < 0.35)
                            {
                                int fa = (int)(195 * (1.0 - sp / 0.35));
                                using (var br = new SolidBrush(Color.FromArgb(fa, 185, 190, 192)))
                                    g.FillRectangle(br, 0, 0, W, H);
                            }
                        }
                        break;
                    }
                case 18:
                    {
                        var bg = LoadFit43(@"03_关键原画\场景底稿\BG18_灰暗废弃村庄街道.jpg");
                        var seq = LoadCelSeq(@"05_透明赛璐珞层\切格序列\cel_18_主角废村慌乱奔跑", 6);
                        var rng = new Random(1800 + celStep);
                        DrawZoomPan(g, bg, 1.10 + 0.04 * p, rng.NextDouble() * 6 - 3, rng.NextDouble() * 6 - 3);
                        DrawSprite(g, seq[celStep % 6], W * 0.50 + Math.Sin(p * 6.0) * 18, H * 0.66, 250);
                        break;
                    }
                case 19:
                    {
                        if (p < 0.28)
                        {
                            double sp = p / 0.28;
                            var bg = LoadFit43(@"03_关键原画\场景底稿\BG19_废村街尾极窄侧门.jpg");
                            DrawZoomPan(g, bg, 1.00 + 0.14 * sp, 0, 0);
                        }
                        else if (p < 0.96)
                        {
                            double sp = (p - 0.28) / 0.68;
                            var im = LoadFit43(@"03_关键原画\shot19_窄门侧身挤入_01.jpg");
                            DrawZoomPan(g, im, 1.02 + 0.14 * sp, 0, -sp * 10);
                        }
                        else
                        {
                            g.Clear(Color.FromArgb(14, 13, 12));
                        }
                        break;
                    }
                case 20:
                    {
                        var bg = LoadFit43(@"03_关键原画\场景底稿\BG20_一尘不染古寺正殿暖阳外景.jpg");
                        var cats = ExtractCharCutout(@"02_角色定妆\09_双猫定妆.jpg", 1.0);
                        var p2 = ExtractCharCutout(@"02_角色定妆\02_主角_后期破旧版.jpg", 0.45);
                        DrawZoomPan(g, bg, 1.14, -55 + p * 110, 8);
                        DrawSprite(g, p2, W * (0.28 - p * 0.08), H * 0.56, 175);
                        DrawSprite(g, cats, W * (0.62 - p * 0.06), H * 0.78, 170);
                        break;
                    }
                case 21:
                    {
                        if (p < 0.60)
                        {
                            double sp = p / 0.60;
                            string[] fns = { @"03_关键原画\shot21_递钱_01.jpg", @"03_关键原画\shot21_递钱_02.jpg", @"03_关键原画\shot21_递钱_03.jpg" };
                            int idx = Math.Min(2, (int)(sp * 3.0));
                            DrawZoomPan(g, LoadFit43(fns[idx]), 1.00 + 0.04 * sp, sp * 6, -sp * 3);
                        }
                        else
                        {
                            double sp = (p - 0.60) / 0.40;
                            string[] fns = { @"03_关键原画\shot21_落泪特写_01.jpg", @"03_关键原画\shot21_落泪特写_02.jpg", @"03_关键原画\shot21_落泪特写_03.jpg", @"03_关键原画\shot21_落泪特写_04.jpg" };
                            int idx = Math.Min(3, (int)(sp * 4.0));
                            DrawZoomPan(g, LoadFit43(fns[idx]), 1.01 + 0.03 * sp, 0, Math.Sin(celStep * 0.7) * 1.6);
                        }
                        break;
                    }
                case 22:
                    {
                        var im1 = LoadFit43(@"03_关键原画\shot22_偏殿蹲地_01.jpg");
                        var im2 = LoadFit43(@"03_关键原画\shot22_偏殿蹲地_02.jpg");
                        var baseIm = p < 0.35 ? im1 : im2;
                        DrawZoomPan(g, baseIm, 1.045 - 0.045 * p, 0, (1.0 - p) * 10);

                        // 走马灯 18% 淡墨闪回
                        if (st > 3.5 && st < 11.5)
                        {
                            string[] memPaths = {
                                @"03_关键原画\shot02_冷饮摊偷窥_01.jpg",
                                @"03_关键原画\场景底稿\BG05_小云家大庭院.jpg",
                                @"03_关键原画\场景底稿\BG11_四季共存山坡全景.jpg",
                                @"03_关键原画\shot13_冰河水下托举_01.jpg",
                                @"03_关键原画\shot21_递钱_01.jpg"
                            };
                            double mt = st - 3.5;
                            int mi = Math.Min(4, (int)(mt / 1.6));
                            double mp = (mt % 1.6) / 1.6;
                            float mAlpha = (float)(0.20 * Math.Sin(mp * Math.PI));
                            DrawSepiaFlashback(g, LoadFit43(memPaths[mi]), mAlpha);
                        }

                        // 36只 8fps 透明手绘蝴蝶飞舞
                        int[] cycle = { 0, 1, 2, 3, 4, 5, 4, 1 };
                        double tStep = celStep / 8.0;
                        foreach (var bp in butterflies)
                        {
                            double age = tStep - bp.tStart;
                            if (age < 0) continue;
                            double x = bp.x0 + bp.vx * age + Math.Sin(age * 1.3 + bp.phase) * 18.0;
                            double y = bp.y0 + bp.vy * age + Math.Sin(age * bp.freqY + bp.phase) * bp.ampY;
                            if (x < -120 || x > W + 120 || y < -120 || y > H + 120) continue;
                            float appear = (float)Math.Min(1.0, age / 0.30);
                            int cIdx = cycle[(celStep * bp.flapSpeed + bp.flapPhase) % cycle.Length];
                            DrawSprite(g, bfCels[cIdx], x, y, 88 * bp.depth, bp.flipX, appear * (bp.depth < 0.45 ? 0.78f : 0.96f));
                        }

                        // 末尾暖米纸渐白
                        if (p > 0.76)
                        {
                            int wa = (int)(245 * Math.Min(1.0, (p - 0.76) / 0.22));
                            using (var br = new SolidBrush(Color.FromArgb(wa, 232, 220, 192)))
                                g.FillRectangle(br, 0, 0, W, H);
                        }
                        break;
                    }
            }
        }

        static void DrawEndTitleCard(Graphics g, double et, double endDur)
        {
            g.Clear(Color.FromArgb(14, 13, 12));
            if (et < 0.30)
            {
                double k = 1.0 - et / 0.30;
                int r = (int)(232 * k + 14 * (1 - k));
                int gr = (int)(220 * k + 13 * (1 - k));
                int b = (int)(192 * k + 12 * (1 - k));
                g.Clear(Color.FromArgb(r, gr, b));
                return;
            }
            double alpha = Math.Min(1.0, (et - 0.30) / 0.45);
            if (et > endDur - 0.45) alpha *= Math.Max(0.0, (endDur - et) / 0.45);
            int aMain = (int)(235 * alpha);
            int aSub = (int)(185 * alpha);
            string[] chars = { "梦", "·", "壹" };
            using (var fBig = new Font("SimSun", 48, FontStyle.Bold, GraphicsUnit.Pixel))
            using (var fSub = new Font("SimSun", 19, FontStyle.Regular, GraphicsUnit.Pixel))
            using (var bMain = new SolidBrush(Color.FromArgb(aMain, 236, 226, 200)))
            using (var bSub = new SolidBrush(Color.FromArgb(aSub, 182, 172, 148)))
            {
                float y0 = H / 2.0f - 115;
                for (int i = 0; i < chars.Length; i++)
                {
                    var sz = g.MeasureString(chars[i], fBig);
                    g.DrawString(chars[i], fBig, bMain, (W - sz.Width) / 2.0f, y0 + i * 74);
                }
                string sub = "一九八〇年代赛璐珞逐帧全片试看版";
                var ssz = g.MeasureString(sub, fSub);
                g.DrawString(sub, fSub, bSub, (W - ssz.Width) / 2.0f, H - 88);
            }
        }

        static void Main(string[] args)
        {
            string timingPath = Path.Combine(RootDir, @"06_音频旁白\narration_timings.json");
            var ser = new JavaScriptSerializer();
            var mf = ser.Deserialize<TimingManifest>(File.ReadAllText(timingPath, Encoding.UTF8));

            string mixWav = Path.Combine(RootDir, @"06_音频旁白\dream_1_5_full_mix.wav");
            BuildFullAudio(mf, mixWav);

            var subCues = BuildSubtitleCues(mf);
            var bfCels = new Bitmap[6];
            for (int i = 0; i < 6; i++)
                bfCels[i] = LoadRawSprite(string.Format(@"05_透明赛璐珞层\butterfly_cel_{0}.png", i + 1));
            var butterflies = MakeButterflies();

            string outMp4 = Path.Combine(RootDir, @"07_成品输出\dream_1_5_full_v1.mp4");
            Directory.CreateDirectory(Path.GetDirectoryName(outMp4));

            // FFmpeg 35mm 老胶片实时调色滤镜 + 封装
            string vf = "gblur=sigma=0.55," +
                "lutrgb=r='clip(round(6.5+224*pow(val/255,0.96)*1.015),0,255)':g='clip(round(5.8+224*pow(val/255,0.96)*0.995),0,255)':b='clip(round(8.5+224*pow(val/255,0.96)*0.935),0,255)'," +
                "vignette=angle=PI/7.5," +
                "noise=c0s=5:c1s=2:c2s=2:allf=t+u";

            var psi = new ProcessStartInfo
            {
                FileName = "ffmpeg",
                Arguments = string.Format("-y -f rawvideo -pix_fmt bgr24 -s {0}x{1} -r {2} -i - -i \"{3}\" -vf \"{4}\" -c:v libx264 -preset medium -crf 21 -pix_fmt yuv420p -c:a aac -b:a 160k -movflags +faststart -shortest \"{5}\"", W, H, FPS, mixWav, vf, outMp4),
                UseShellExecute = false,
                RedirectStandardInput = true,
                RedirectStandardError = true,
                CreateNoWindow = true
            };

            Console.WriteLine("Launching FFmpeg render pipeline -> " + outMp4);
            var proc = Process.Start(psi);
            string ffErr = "";
            proc.ErrorDataReceived += (s, e) => { if (e.Data != null) ffErr += e.Data + "\n"; };
            proc.BeginErrorReadLine();

            int totalFrames = (int)Math.Round(mf.totalDur * FPS);
            byte[] frameBytes = new byte[W * H * 3];
            string prevKey = "";

            using (var canvas = new Bitmap(W, H, PixelFormat.Format24bppRgb))
            using (var g = Graphics.FromImage(canvas))
            using (var subFont = new Font("SimSun", 25, FontStyle.Bold, GraphicsUnit.Pixel))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

                var rect = new Rectangle(0, 0, W, H);
                int subIdx = 0;

                for (int f = 0; f < totalFrames; f++)
                {
                    double t = (double)f / FPS;
                    while (subIdx < subCues.Count && t > subCues[subIdx].t1) subIdx++;
                    string subText = (subIdx < subCues.Count && t >= subCues[subIdx].t0 && t <= subCues[subIdx].t1) ? subCues[subIdx].text : "";

                    if (t < mf.totalShotDur)
                    {
                        ShotCfg curShot = mf.shots[mf.shots.Count - 1];
                        foreach (var sc in mf.shots)
                        {
                            if (t >= sc.start && t < sc.start + sc.dur) { curShot = sc; break; }
                        }
                        double st = t - curShot.start;
                        int stepFps = curShot.shot == 13 ? 6 : 8;
                        int hold = FPS / stepFps;
                        int celStep = (int)(st * stepFps);

                        // 精确节点分桶防止关键转场帧延迟（如镜08冲击帧与黑屏）
                        int subPhase = 0;
                        if (curShot.shot == 8) subPhase = st < 8.98 ? 0 : (st < 9.28 ? 1 : 2);
                        else if (curShot.shot == 19) subPhase = st >= curShot.dur * 0.96 ? 1 : 0;

                        string cacheKey = string.Format("{0}:{1}:{2}:{3}", curShot.shot, celStep, subPhase, subText);
                        if (cacheKey != prevKey)
                        {
                            double steppedSt = (double)celStep / stepFps;
                            if (curShot.shot == 8) steppedSt = st;
                            RenderShotFrame(g, curShot.shot, steppedSt, curShot.dur, celStep, bfCels, butterflies);
                            if (!string.IsNullOrEmpty(subText) && !(curShot.shot == 22 && steppedSt / curShot.dur > 0.88))
                                DrawSubtitle(g, subFont, subText);

                            BitmapData bd = canvas.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                            Marshal.Copy(bd.Scan0, frameBytes, 0, frameBytes.Length);
                            canvas.UnlockBits(bd);
                            prevKey = cacheKey;
                        }
                    }
                    else
                    {
                        double et = t - mf.totalShotDur;
                        int eStep = (int)(et * 12);
                        string cacheKey = "END:" + eStep;
                        if (cacheKey != prevKey)
                        {
                            DrawEndTitleCard(g, et, mf.endCardDur);
                            BitmapData bd = canvas.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                            Marshal.Copy(bd.Scan0, frameBytes, 0, frameBytes.Length);
                            canvas.UnlockBits(bd);
                            prevKey = cacheKey;
                        }
                    }

                    proc.StandardInput.BaseStream.Write(frameBytes, 0, frameBytes.Length);
                    if (f % 480 == 0)
                        Console.WriteLine(string.Format("Progress: {0}/{1} frames ({2:F1}%)", f, totalFrames, 100.0 * f / totalFrames));
                }
                proc.StandardInput.BaseStream.Flush();
                proc.StandardInput.Close();
            }

            proc.WaitForExit();
            if (proc.ExitCode != 0)
            {
                Console.Error.WriteLine("FFmpeg failed:\n" + ffErr);
                Environment.Exit(1);
            }
            Console.WriteLine("RENDER_COMPLETE -> " + outMp4);
        }
    }
}
