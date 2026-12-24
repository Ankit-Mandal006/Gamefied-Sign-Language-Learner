using UnityEngine;

namespace SignLanguageLearner.Duolingo
{
    /// <summary>
    /// Procedural UI sound effects (Duolingo-inspired chimes & taps) with zero external audio assets required.
    /// </summary>
    public class DuolingoAudioFX : MonoBehaviour
    {
        private AudioSource _source;
        private AudioClip _tapClip;
        private AudioClip _correctClip;
        private AudioClip _wrongClip;
        private AudioClip _completeClip;
        private AudioClip _stepClip;

        private void Awake()
        {
            _source = gameObject.AddComponent<AudioSource>();
            _source.playOnAwake = false;
            _source.volume = 0.45f;

            _tapClip = CreateTone(new[] { 620f }, 0.055f, 0.25f);
            _stepClip = CreateTone(new[] { 587f, 784f }, 0.14f, 0.35f);
            _correctClip = CreateTone(new[] { 523.25f, 659.25f, 783.99f }, 0.26f, 0.42f);
            _wrongClip = CreateTone(new[] { 260f, 210f }, 0.24f, 0.34f);
            _completeClip = CreateTone(new[] { 523.25f, 659.25f, 783.99f, 1046.5f }, 0.52f, 0.45f);
        }

        public void PlayTap() => Play(_tapClip);
        public void PlayStep() => Play(_stepClip);
        public void PlayCorrect() => Play(_correctClip);
        public void PlayWrong() => Play(_wrongClip);
        public void PlayComplete() => Play(_completeClip);

        private void Play(AudioClip clip)
        {
            if (_source != null && clip != null)
            {
                _source.PlayOneShot(clip);
            }
        }

        private static AudioClip CreateTone(float[] notes, float totalDuration, float gain)
        {
            const int sampleRate = 44100;
            int totalSamples = Mathf.Max(1, Mathf.RoundToInt(sampleRate * totalDuration));
            var data = new float[totalSamples];

            int samplesPerNote = Mathf.Max(1, totalSamples / notes.Length);
            for (int n = 0; n < notes.Length; n++)
            {
                float freq = notes[n];
                int start = n * samplesPerNote;
                int end = n == notes.Length - 1 ? totalSamples : Mathf.Min(totalSamples, start + samplesPerNote);
                int len = Mathf.Max(1, end - start);

                for (int i = 0; i < len; i++)
                {
                    float t = (float)i / sampleRate;
                    float env = Mathf.Clamp01(i / 220f) * Mathf.Exp(-3.2f * i / len);
                    float wave = Mathf.Sin(2f * Mathf.PI * freq * t) + 0.25f * Mathf.Sin(4f * Mathf.PI * freq * t);
                    data[start + i] = wave * env * gain;
                }
            }

            var clip = AudioClip.Create("ProceduralFX", totalSamples, 1, sampleRate, false);
            clip.SetData(data, 0);
            return clip;
        }
    }
}
