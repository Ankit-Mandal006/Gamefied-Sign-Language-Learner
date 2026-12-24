using System;
using System.Collections.Generic;

namespace SignLanguageLearner.Gameplay
{
    [Serializable]
    public class SignLevelData
    {
        public string levelName;
        public List<string> targetSigns = new List<string>();
        public int xpRewardPerSign = 25;
        public int pointsPerSign = 100;
    }
}
