using System;
using System.Collections.Generic;
using UnityEngine;

namespace SignLanguageLearner.Duolingo
{
    public enum ExerciseType
    {
        MultipleChoice,
        GuidedSign,
        UnassistedSign,
        SequenceSign
    }

    [Serializable]
    public class ExerciseData
    {
        public ExerciseType type;
        public string prompt;
        public string targetSign;
        public string[] choices;
        public int correctChoiceIndex;
        public string[] sequenceSigns;
        public string tip;
    }

    [Serializable]
    public class LessonData
    {
        public string id;
        public int unitIndex;
        public string title;
        public string subtitle;
        public int xpReward = 25;
        public string[] focusSigns;
        public List<ExerciseData> exercises = new List<ExerciseData>();
    }

    [Serializable]
    public class UnitData
    {
        public int index;
        public string title;
        public string description;
        public Color accentColor;
        public Color accentLipColor;
        public List<LessonData> lessons = new List<LessonData>();
    }

    public static class DefaultCurriculum
    {
        public static List<UnitData> Build()
        {
            var units = new List<UnitData>
            {
                // Each unit pairs DISTINCT handshapes (Open Palm + Fist/Pinch + Point/Y/H) so signs never collide!
                BuildUnit(0, "UNIT 1", "Greetings & Basics",
                    new Color(0.345f, 0.800f, 0.008f), new Color(0.275f, 0.639f, 0.008f),
                    new[] { "hello", "yes", "where", "no", "play" },
                    new[] { "Say Hello", "Yes, No & Play" }),

                BuildUnit(1, "UNIT 2", "Polite & Action Signs",
                    new Color(0.110f, 0.690f, 0.965f), new Color(0.078f, 0.518f, 0.722f),
                    new[] { "stop", "sorry", "sign", "thank you", "who" },
                    new[] { "Stop & Sorry", "Thanks & Who" }),

                BuildUnit(2, "UNIT 3", "Everyday Expressions",
                    new Color(0.808f, 0.510f, 1.000f), new Color(0.604f, 0.298f, 0.780f),
                    new[] { "please", "love", "go", "good", "friend" },
                    new[] { "Please & Love", "Good Friends" }),

                BuildUnit(3, "UNIT 4", "Food & Home",
                    new Color(1.000f, 0.588f, 0.000f), new Color(0.788f, 0.435f, 0.000f),
                    new[] { "bad", "help", "name", "drink", "when" },
                    new[] { "Help & Name", "Drink & When" }),

                BuildUnit(4, "UNIT 5", "Family & Daily Words",
                    new Color(1.000f, 0.294f, 0.431f), new Color(0.780f, 0.176f, 0.302f),
                    new[] { "eat", "no", "why", "home", "play" },
                    new[] { "Eat & Why", "Home & Play" }),

                BuildUnit(5, "UNIT 6", "Learning & Review",
                    new Color(0.149f, 0.776f, 0.855f), new Color(0.078f, 0.557f, 0.627f),
                    new[] { "water", "help", "who", "book", "sorry" },
                    new[] { "Water & Help", "Book & Review" })
            };

            return units;
        }

        private static UnitData BuildUnit(
            int unitIndex,
            string label,
            string description,
            Color accent,
            Color lip,
            string[] words,
            string[] lessonTitles)
        {
            var unit = new UnitData
            {
                index = unitIndex,
                title = label,
                description = description,
                accentColor = accent,
                accentLipColor = lip
            };

            string[] distractorsPool =
            {
                "hello", "yes", "no", "thank you", "please", "help", "sorry", "good", "bad", "love",
                "who", "what", "where", "when", "why", "eat", "drink", "water", "home", "book",
                "friend", "family", "mother", "father", "name", "learn", "sign", "go", "stop", "play"
            };

            // Lesson 1: first 3 words
            var l1Words = new[] { words[0], words[1], words[2] };
            unit.lessons.Add(CreateLesson(
                $"u{unitIndex}_l1",
                unitIndex,
                lessonTitles[0],
                $"{Cap(l1Words[0])}, {Cap(l1Words[1])}, {Cap(l1Words[2])}",
                25,
                l1Words,
                distractorsPool));

            // Lesson 2: remaining 2 words + review of word 1 (keeps all 3 handshapes distinct!)
            var l2Words = new[] { words[3], words[4], words[1] };
            unit.lessons.Add(CreateLesson(
                $"u{unitIndex}_l2",
                unitIndex,
                lessonTitles[1],
                $"{Cap(l2Words[0])}, {Cap(l2Words[1])}, review",
                35,
                l2Words,
                distractorsPool));

            return unit;
        }

        private static LessonData CreateLesson(
            string id,
            int unitIndex,
            string title,
            string subtitle,
            int xpReward,
            string[] words,
            string[] pool)
        {
            var lesson = new LessonData
            {
                id = id,
                unitIndex = unitIndex,
                title = title,
                subtitle = subtitle,
                xpReward = xpReward,
                focusSigns = words
            };

            // 1. Watch 3D & Choose word 0
            lesson.exercises.Add(MakeMcq(words[0], pool, unitIndex * 7 + 1));

            // 2. Guided sign word 0
            lesson.exercises.Add(new ExerciseData
            {
                type = ExerciseType.GuidedSign,
                prompt = $"Sign \"{Cap(words[0])}\"",
                targetSign = words[0],
                tip = "Watch the 3D hand loop, then mirror it on your webcam."
            });

            // 3. Watch 3D & Choose word 1
            lesson.exercises.Add(MakeMcq(words[1], pool, unitIndex * 7 + 3));

            // 4. Guided sign word 1
            lesson.exercises.Add(new ExerciseData
            {
                type = ExerciseType.GuidedSign,
                prompt = $"Sign \"{Cap(words[1])}\"",
                targetSign = words[1],
                tip = "Use Slow-Mo (0.5x) or drag the 3D hand to inspect finger curl."
            });

            // 5. Unassisted recall word 2 (guide hidden with optional Peek)
            lesson.exercises.Add(new ExerciseData
            {
                type = ExerciseType.UnassistedSign,
                prompt = $"Recall \"{Cap(words[2])}\"",
                targetSign = words[2],
                tip = "Try from memory first! Tap Peek if you need a hint."
            });

            // 6. Sequence sign chaining word 0 -> word 1
            lesson.exercises.Add(new ExerciseData
            {
                type = ExerciseType.SequenceSign,
                prompt = "Sign the sequence",
                targetSign = words[0],
                sequenceSigns = new[] { words[0], words[1] },
                tip = "Lock in each sign one by one to complete the chain!"
            });

            return lesson;
        }

        private static ExerciseData MakeMcq(string target, string[] pool, int seed)
        {
            var options = new List<string> { target };
            var rng = new System.Random(seed + target.GetHashCode());

            int guard = 0;
            while (options.Count < 4 && guard < 200)
            {
                guard++;
                string candidate = pool[rng.Next(pool.Length)];
                if (!options.Contains(candidate))
                {
                    options.Add(candidate);
                }
            }

            // Deterministic shuffle
            for (int i = options.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                string tmp = options[i];
                options[i] = options[j];
                options[j] = tmp;
            }

            int correctIdx = options.IndexOf(target);
            for (int i = 0; i < options.Count; i++)
            {
                options[i] = Cap(options[i]);
            }

            return new ExerciseData
            {
                type = ExerciseType.MultipleChoice,
                prompt = "Which ASL sign is this?",
                targetSign = target,
                choices = options.ToArray(),
                correctChoiceIndex = correctIdx,
                tip = "Follow the colored finger tips and motion trail."
            };
        }

        public static string Cap(string s)
        {
            if (string.IsNullOrEmpty(s)) return s;
            return char.ToUpperInvariant(s[0]) + s.Substring(1);
        }
    }
}
