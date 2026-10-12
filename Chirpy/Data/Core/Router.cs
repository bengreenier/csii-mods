using System;
using System.Collections.Generic;
using System.Linq;

namespace Chirpy.Data
{
    // One lookup Chirpy makes before asking the model: a tool and its argument.
    public sealed class Lookup
    {
        public string Tool;
        // The topic (get_data), target (describe) or kind (list).
        public string Argument;

        public Lookup(string tool, string argument)
        {
            Tool = tool;
            Argument = argument;
        }

        public string ArgumentName =>
            Tool == Catalog.DescribeTool ? "target" : Tool == Catalog.ListTool ? "kind" : "topic";

        public override string ToString() => $"{Tool}({Argument})";
    }

    // Picks the lookups a question clearly needs, before the model runs, so
    // the answer doesn't depend on a small model choosing the right tool:
    // - "this", "here", "selected"...: describe the player's selection;
    // - a kind of building named ("schools", "my water pump"): list that kind;
    // - words that name a topic: that topic.
    // The model sees these results and can still look up more. Game-free, so
    // the evaluation (Chirpy.Eval) runs exactly this code.
    public static class Router
    {
        // Lookups made per question at most.
        public const int MaxLookups = 2;

        private static readonly char[] kSeparators = { ' ', ',', '.', '?', '!', ';', ':', '"', '(', ')' };

        private static readonly HashSet<string> kSelectionWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "this", "here", "selected", "selection", "it's", "its",
        };

        // "it" alone is too common ("is it raining?"); it counts only with these.
        private static readonly string[] kSelectionPhrases = { "about it", "is it doing", "with it", "fix it", "this one", "that one" };

        // Too generic to pick a topic: they appear in many descriptions.
        private static readonly HashSet<string> kGenericWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "a", "an", "the", "of", "in", "on", "at", "to", "for", "and", "or", "is", "are", "was", "be", "do", "does", "did", "i", "my", "me", "we", "our",
            "you", "your", "how", "what", "why", "when", "where", "who", "which", "much", "many", "there", "any", "some", "enough", "too", "more", "less",
            "city", "cities", "people", "citizens", "citizen", "residents", "resident", "number", "numbers", "doing", "going", "get", "got", "have", "has",
            "can", "should", "need", "want", "right", "now", "lately", "good", "bad", "well", "it", "its", "this", "that", "here", "than", "before",
        };

        // knownNames: names of things in the city that describe can find by
        // name (lines, districts, named buildings). A question naming one
        // describes it ("How is Bus line 3 doing?").
        public static List<Lookup> Route(Catalog catalog, string question, bool hasSelection, IEnumerable<string> knownNames = null)
        {
            var lookups = new List<Lookup>();
            var text = (question ?? "").ToLowerInvariant();
            var words = text.Split(kSeparators, StringSplitOptions.RemoveEmptyEntries).ToList();

            var named = NamedThing(text, knownNames);
            if (named != null)
                lookups.Add(new Lookup(Catalog.DescribeTool, named));
            var onlyHere = false;
            if (named == null && RefersToSelection(text, words, out onlyHere))
                lookups.Add(new Lookup(Catalog.DescribeTool, Catalog.SelectedTarget));
            // A question about one thing gets only that thing: city-wide topics
            // beside it were answered as if about it ("nearby" city problems for
            // "what's wrong with this building", 2026-10-11). The model can
            // still look more up. A plain "here" may mean the whole city ("are
            // people happy here?"), so it keeps the city-wide lookups too.
            if (lookups.Count > 0 && !onlyHere) return lookups;

            // Naming a kind of building lists them all, with their problems first.
            var kind = MatchKind(catalog, words);
            if (kind != null)
                lookups.Add(new Lookup(Catalog.ListTool, kind.Id));

            if (lookups.Count < MaxLookups)
            {
                var topic = MatchTopic(catalog, words);
                if (topic != null) lookups.Add(new Lookup(Catalog.GetDataTool, topic.Id));
            }
            return lookups.Take(MaxLookups).ToList();
        }

        // The longest known name the question contains as whole words.
        private static string NamedThing(string text, IEnumerable<string> knownNames)
        {
            if (knownNames == null) return null;
            string best = null;
            foreach (var name in knownNames)
            {
                if (string.IsNullOrWhiteSpace(name) || name.Length < 4) continue;
                var index = text.IndexOf(name.ToLowerInvariant(), StringComparison.Ordinal);
                if (index < 0) continue;
                var end = index + name.Length;
                var wholeWords = (index == 0 || !char.IsLetterOrDigit(text[index - 1])) && (end == text.Length || !char.IsLetterOrDigit(text[end]));
                if (wholeWords && (best == null || name.Length > best.Length)) best = name;
            }
            return best;
        }

        // True when the question clearly means the selection.
        public static bool ClearlyAboutSelection(string question)
        {
            var text = (question ?? "").ToLowerInvariant();
            var words = text.Split(kSeparators, StringSplitOptions.RemoveEmptyEntries).ToList();
            return RefersToSelection(text, words, out var onlyHere) && !onlyHere;
        }

        private static bool RefersToSelection(string text, List<string> words, out bool onlyHere)
        {
            onlyHere = false;
            // "in general", "overall": the whole city.
            if (text.Contains("in general") || words.Contains("overall")) return false;
            var here = false;
            for (var i = 0; i < words.Count; i++)
            {
                if (!kSelectionWords.Contains(words[i])) continue;
                // "this week", "this city": not the selection.
                if (words[i] == "this" && i + 1 < words.Count && (kTimeWords.Contains(words[i + 1]) || kNotSelection.Contains(words[i + 1]))) continue;
                if (words[i] == "here") { here = true; continue; }
                return true;
            }
            if (kSelectionPhrases.Any(text.Contains)) return true;
            onlyHere = here;
            return here;
        }

        // "this city", "this town", "this game": the whole city, not a selection.
        private static readonly HashSet<string> kNotSelection = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "city", "town", "game", "map", "save",
        };

        private static readonly HashSet<string> kTimeWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "week", "month", "year", "day", "morning", "evening", "afternoon", "night", "time", "season", "summer", "winter", "spring", "autumn", "fall", "game", "session",
        };

        // A kind named by any specific word of its id or title, singular or
        // plural ("school(s)", "hospital(s)", "clinic(s)", "pump(s)", "line(s)").
        private static ListKind MatchKind(Catalog catalog, List<string> words)
        {
            var stems = new HashSet<string>(words.Select(Stem));
            return catalog.Kinds.FirstOrDefault(kind =>
                Stems(kind.Id + " " + kind.Title).Any(n => !kGenericWords.Contains(n) && !kKindFillerWords.Contains(n) && stems.Contains(n)));
        }

        // Words in kind titles that don't identify the kind on their own.
        private static readonly HashSet<string> kKindFillerWords = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "station", "facility", "plant", "outlet", "transit", "and",
        };

        // The listed topic whose id, title or description shares the most
        // specific words with the question; null when nothing specific matches.
        private static Topic MatchTopic(Catalog catalog, List<string> words)
        {
            var wanted = words.Where(w => !kGenericWords.Contains(w)).Select(Stem).Distinct().ToList();
            if (wanted.Count == 0) return null;

            // Ties go to the topic matching more of the question's words: "healthcare
            // budget" is services (both words), not budget (one, in its name).
            var best = catalog.ListedTopics
                .Select(t => (topic: t, score: Score(t, wanted), matched: Matched(t, wanted)))
                .OrderByDescending(x => x.score)
                .ThenByDescending(x => x.matched)
                .FirstOrDefault();
            return best.score >= 2 ? best.topic : null;
        }

        private static int Matched(Topic topic, List<string> wanted)
        {
            var words = new HashSet<string>(Stems(topic.Id + " " + topic.Title + " " + string.Join(" ", topic.Keywords) + " " + topic.Description));
            return wanted.Count(words.Contains);
        }

        // Id, title and keyword words count double: they name the topic.
        private static int Score(Topic topic, List<string> wanted)
        {
            var name = new HashSet<string>(Stems(topic.Id + " " + topic.Title + " " + string.Join(" ", topic.Keywords)));
            var description = new HashSet<string>(Stems(topic.Description));
            var score = 0;
            foreach (var word in wanted)
            {
                if (name.Contains(word)) score += 2;
                else if (description.Contains(word)) score += 1;
            }
            return score;
        }

        private static IEnumerable<string> Stems(string text) =>
            (text ?? "").ToLowerInvariant().Split(new[] { ' ', ',', '.', '(', ')', ':', ';', '/', '\'', '-' }, StringSplitOptions.RemoveEmptyEntries).Select(Stem);

        // Crude English stemming: enough to match "schools"/"school",
        // "polluted"/"pollution" is left to the description wording.
        private static string Stem(string word)
        {
            if (word.Length > 4 && word.EndsWith("ies")) return word.Substring(0, word.Length - 3) + "y";
            if (word.Length > 3 && word.EndsWith("es") && (word.EndsWith("ches") || word.EndsWith("shes") || word.EndsWith("sses"))) return word.Substring(0, word.Length - 2);
            if (word.Length > 3 && word.EndsWith("s") && !word.EndsWith("ss")) return word.Substring(0, word.Length - 1);
            return word;
        }
    }
}
