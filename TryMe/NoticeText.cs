using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace TryMe;

/// <summary>The words of a Windows notification, out of the XML an app sent.</summary>
public static class NoticeText
{
    /// <summary>First line and the rest; null when there is nothing to read in it.</summary>
    public static (string Title, string Text)? Parse(byte[] payload)
    {
        string xml = payload.Length > 1 && payload[0] == 0xFF && payload[1] == 0xFE ? Encoding.Unicode.GetString(payload) : Encoding.UTF8.GetString(payload);
        try
        {
            XElement? shown = XDocument.Parse(xml.TrimStart('\uFEFF').TrimEnd('\0')).Descendants("binding").FirstOrDefault();
            if (shown is null) return null;
            List<string> lines = shown.Descendants("text")
                .Where(t => (string?)t.Attribute("placement") != "attribution") // "via Chrome" and the like
                .Select(t => string.Join(' ', t.Value.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
                .Where(t => t.Length > 0).ToList();
            return lines.Count == 0 ? null : (lines[0], string.Join("  ", lines.Skip(1)));
        }
        catch (XmlException) { return null; }
    }
}
