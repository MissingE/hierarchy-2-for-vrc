using UnityEngine;

namespace Hierarchy2.VRChat
{
    // Column and field names stay in English like the SDK; only explanations are translated.
    internal static class Text
    {
        static readonly bool korean = Application.systemLanguage == SystemLanguage.Korean;

        internal static string L(string english, string koreanText) => korean ? koreanText : english;
    }
}
