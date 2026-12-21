using System;
using System.IO;
using System.Media;
using System.Windows.Media;

namespace DesktopStickyNotes
{
    public static class SoundService
    {
        public class SoundOption
        {
            public string Id { get; set; }
            public string Name { get; set; }
        }

        public static SoundOption[] BuiltinOptions = new SoundOption[]
        {
            new SoundOption { Id = "chime",  Name = "清脆风铃" },
            new SoundOption { Id = "bell",   Name = "柔和叮咚" },
            new SoundOption { Id = "melody", Name = "轻快八音盒" },
            new SoundOption { Id = "urgent", Name = "紧急三连音" },
            new SoundOption { Id = "system", Name = "系统默认提示音" },
            new SoundOption { Id = "silent", Name = "静音（仅弹窗）" },
            new SoundOption { Id = "custom", Name = "自定义音频 (.mp3/.wav)" }
        };

        private static MediaPlayer _mediaPlayer;
        private static SoundPlayer _soundPlayer;
        private static MemoryStream _soundStream;

        public static void Stop()
        {
            try
            {
                if (_soundPlayer != null)
                {
                    _soundPlayer.Stop();
                    _soundPlayer.Dispose();
                    _soundPlayer = null;
                }
            }
            catch { }
            try
            {
                if (_soundStream != null)
                {
                    _soundStream.Dispose();
                    _soundStream = null;
                }
            }
            catch { }
            try
            {
                if (_mediaPlayer != null)
                {
                    _mediaPlayer.Stop();
                    _mediaPlayer.Close();
                    _mediaPlayer = null;
                }
            }
            catch { }
        }

        public static void Play(string soundId, string customPath)
        {
            Stop();
            string id = string.IsNullOrEmpty(soundId) ? "chime" : soundId;

            if (id == "silent") return;

            if (id == "system")
            {
                try { SystemSounds.Exclamation.Play(); } catch { }
                return;
            }

            if (id == "custom" && !string.IsNullOrEmpty(customPath) && File.Exists(customPath))
            {
                try
                {
                    _mediaPlayer = new MediaPlayer();
                    _mediaPlayer.Open(new Uri(customPath, UriKind.Absolute));
                    _mediaPlayer.Volume = 0.85;
                    _mediaPlayer.Play();
                    return;
                }
                catch
                {
                    // fallback to chime
                }
            }

            try
            {
                byte[] wav = SynthesizeTone(id);
                _soundStream = new MemoryStream(wav);
                _soundPlayer = new SoundPlayer(_soundStream);
                _soundPlayer.Play();
            }
            catch
            {
                try { SystemSounds.Exclamation.Play(); } catch { }
            }
        }

        private static byte[] SynthesizeTone(string id)
        {
            int sampleRate = 22050;
            double[] freqs;
            double[] durs;
            double[] gaps;

            if (id == "bell")
            {
                // Warm two-tone doorbell E5 -> C5
                freqs = new double[] { 659.25, 523.25 };
                durs  = new double[] { 0.35, 0.55 };
                gaps  = new double[] { 0.02, 0.0 };
            }
            else if (id == "melody")
            {
                // Music box arpeggio C5-D5-E5-G5-C6
                freqs = new double[] { 523.25, 587.33, 659.25, 783.99, 1046.50 };
                durs  = new double[] { 0.16, 0.16, 0.16, 0.18, 0.45 };
                gaps  = new double[] { 0.02, 0.02, 0.02, 0.02, 0.0 };
            }
            else if (id == "urgent")
            {
                // Crisp triple pulse A5
                freqs = new double[] { 880.0, 880.0, 1046.5, 880.0, 880.0, 1046.5 };
                durs  = new double[] { 0.10, 0.10, 0.16, 0.10, 0.10, 0.22 };
                gaps  = new double[] { 0.06, 0.06, 0.18, 0.06, 0.06, 0.0 };
            }
            else
            {
                // Default "chime": C5-E5-G5-C6
                freqs = new double[] { 523.25, 659.25, 783.99, 1046.50 };
                durs  = new double[] { 0.20, 0.20, 0.22, 0.48 };
                gaps  = new double[] { 0.02, 0.02, 0.02, 0.0 };
            }

            int totalSamples = 0;
            for (int i = 0; i < freqs.Length; i++)
            {
                totalSamples += (int)((durs[i] + gaps[i]) * sampleRate);
            }

            short[] pcm = new short[totalSamples];
            int cursor = 0;
            for (int n = 0; n < freqs.Length; n++)
            {
                int noteSamples = (int)(durs[n] * sampleRate);
                int gapSamples = (int)(gaps[n] * sampleRate);
                double freq = freqs[n];

                for (int i = 0; i < noteSamples; i++)
                {
                    double t = (double)i / sampleRate;
                    // Smooth attack + exponential decay with soft 2nd harmonic
                    double attack = Math.Min(1.0, t / 0.012);
                    double decay = Math.Exp(-4.2 * t / durs[n]);
                    double wave = 0.78 * Math.Sin(2.0 * Math.PI * freq * t)
                                + 0.22 * Math.Sin(2.0 * Math.PI * freq * 2.0 * t);
                    double sample = attack * decay * wave * 0.55;
                    pcm[cursor + i] = (short)(sample * short.MaxValue);
                }
                cursor += noteSamples + gapSamples;
            }

            using (MemoryStream ms = new MemoryStream())
            using (BinaryWriter bw = new BinaryWriter(ms))
            {
                int dataSize = pcm.Length * 2;
                bw.Write(new char[] { 'R', 'I', 'F', 'F' });
                bw.Write(36 + dataSize);
                bw.Write(new char[] { 'W', 'A', 'V', 'E' });
                bw.Write(new char[] { 'f', 'm', 't', ' ' });
                bw.Write(16);
                bw.Write((short)1); // PCM
                bw.Write((short)1); // Mono
                bw.Write(sampleRate);
                bw.Write(sampleRate * 2);
                bw.Write((short)2);
                bw.Write((short)16);
                bw.Write(new char[] { 'd', 'a', 't', 'a' });
                bw.Write(dataSize);
                for (int i = 0; i < pcm.Length; i++) bw.Write(pcm[i]);
                return ms.ToArray();
            }
        }
    }
}
