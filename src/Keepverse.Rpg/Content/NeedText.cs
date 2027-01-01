using System.Globalization;
using Keepverse.Actor;

namespace Keepverse.Rpg;

internal static class NeedText
{
    public static string Of(RpgContent content, Need need) => string.Join(", ", content.Attributes.All.Where(a => need.Scores.ContainsKey(a.Id))
        .Select(a => a.Name + " " + need.Scores[a.Id].ToString(CultureInfo.InvariantCulture)));
}
