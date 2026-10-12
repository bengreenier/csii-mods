using System.Collections.Generic;
using System.Text.RegularExpressions;
using Colossal.UI.Binding;
using Game.UI;

namespace Chirpy.Data
{
    // Turns a NameSystem.Name into the text the UI shows. Name keeps its
    // parts private and only writes them as JSON, so this captures that JSON
    // (an IJsonWriter) and renders it as the UI's names code does
    // (index.js: names.CustomName / LocalizedName / FormattedName):
    // - custom: the name as is;
    // - localized: the id translated (minus " (copy)"), else the id;
    // - formatted: the translated id with {KEY} placeholders replaced by the
    //   arguments, each translated if it's a locale id.
    public static class NameRenderer
    {
        private static readonly Regex kPlaceholder = new Regex(@"\{([^{}]+)\}");

        public static string Render(NameSystem.Name name)
        {
            var writer = new CaptureWriter();
            name.Write(writer);
            switch (writer.Type)
            {
                case "names.CustomName":
                    return writer.Id ?? "";
                case "names.LocalizedName":
                case "names.FormattedName":
                {
                    var id = (writer.Id ?? "").Replace(" (copy)", "");
                    var text = GameData.Localize(id, null);
                    if (text == null) return id;
                    if (writer.Type == "names.LocalizedName" || writer.Args.Count == 0) return text;
                    return Substitute(text, writer.Args);
                }
                default:
                    return "";
            }
        }

        // The UI's substitute(): {KEY} or {KEY:format}; unknown keys stay.
        public static string Substitute(string text, IDictionary<string, string> args) =>
            kPlaceholder.Replace(text, match =>
            {
                var key = match.Groups[1].Value.Split(':')[0];
                return args.TryGetValue(key, out var value) ? value : match.Value;
            });

        private sealed class CaptureWriter : IJsonWriter
        {
            public string Type;
            public string Id;
            public readonly Dictionary<string, string> Args = new Dictionary<string, string>();

            private string _property;
            private string _pendingKey;
            private bool _inArgs;

            public string debugName => nameof(NameRenderer);

            public void TypeBegin(string typeName)
            {
                if (Type == null) Type = typeName;
            }

            public void TypeEnd()
            {
            }

            public void MapBegin(uint size) => _inArgs = _property == "nameArgs";

            public void MapEnd() => _inArgs = false;

            public void ArrayBegin(uint size)
            {
            }

            public void ArrayEnd()
            {
            }

            public void PropertyName(string property) => _property = property;

            public void Write(string value)
            {
                if (_inArgs)
                {
                    if (_pendingKey == null)
                    {
                        _pendingKey = value;
                    }
                    else
                    {
                        Args[_pendingKey] = GameData.Localize(value, value);
                        _pendingKey = null;
                    }
                }
                else if (_property == "name" || _property == "nameId")
                {
                    Id = value;
                }
            }

            public void WriteNull()
            {
            }

            public void Write(bool value)
            {
            }

            public void Write(int value) => Write(value.ToString());

            public void Write(uint value) => Write(value.ToString());

            public void Write(long value) => Write(value.ToString());

            public void Write(ulong value) => Write(value.ToString());

            public void Write(float value) => Write(value.ToString());

            public void Write(double value) => Write(value.ToString());
        }
    }
}
