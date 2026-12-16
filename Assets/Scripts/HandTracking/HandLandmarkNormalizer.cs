using UnityEngine;

namespace SignLanguageLearner.HandTracking
{
    /// <summary>
    /// Normalizes 21 MediaPipe hand landmarks relative to the wrist (index 0)
    /// and hand scale (wrist-to-middle-MCP distance) for translation and scale invariance.
    /// </summary>
    public static class HandLandmarkNormalizer
    {
        private const int WristIndex = 0;
        private const int MiddleMcpIndex = 9;
        private const float MinScale = 1e-4f;

        /// <summary>
        /// Normalizes 21 raw landmarks into <paramref name="output"/>.
        /// </summary>
        public static void Normalize(Vector3[] rawLandmarks, Vector3[] output)
        {
            if (rawLandmarks == null || output == null || rawLandmarks.Length < 21 || output.Length < 21)
            {
                return;
            }

            Vector3 wrist = rawLandmarks[WristIndex];
            float scale = Vector3.Distance(wrist, rawLandmarks[MiddleMcpIndex]);

            if (scale < MinScale)
            {
                // Fallback to max distance from wrist if middle MCP is too close
                float maxDist = 0f;
                for (int i = 1; i < 21; i++)
                {
                    float d = Vector3.Distance(wrist, rawLandmarks[i]);
                    if (d > maxDist)
                    {
                        maxDist = d;
                    }
                }
                scale = Mathf.Max(maxDist, MinScale);
            }

            float invScale = 1f / scale;
            for (int i = 0; i < 21; i++)
            {
                output[i] = (rawLandmarks[i] - wrist) * invScale;
            }
        }
    }
}
