using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace IphoneDeck.Core;

/// <summary>Plist XML minimal (dict, string, integer, bool, data, array) pour usbmuxd.</summary>
public static class Plist
{
    public static byte[] Serialize(IDictionary<string, object> dict)
    {
        var doc = new XDocument(
            new XDeclaration("1.0", "UTF-8", null),
            new XDocumentType("plist", "-//Apple//DTD PLIST 1.0//EN", "http://www.apple.com/DTDs/PropertyList-1.0.dtd", null),
            new XElement("plist", new XAttribute("version", "1.0"), ToElement(dict)));
        var sb = new StringBuilder();
        using (var w = new Utf8StringWriter(sb)) doc.Save(w);
        return Encoding.UTF8.GetBytes(sb.ToString());
    }

    public static Dictionary<string, object> Parse(byte[] data)
    {
        var doc = XDocument.Parse(Encoding.UTF8.GetString(data).TrimEnd('\0'));
        var root = doc.Root?.Elements().FirstOrDefault() ?? throw new InvalidDataException("Plist vide");
        return FromElement(root) as Dictionary<string, object> ?? throw new InvalidDataException("La racine n'est pas un dict");
    }

    static XElement ToElement(object value) => value switch
    {
        string s => new XElement("string", s),
        bool b => new XElement(b ? "true" : "false"),
        int or long or uint or ushort => new XElement("integer", Convert.ToInt64(value).ToString(CultureInfo.InvariantCulture)),
        byte[] bytes => new XElement("data", Convert.ToBase64String(bytes)),
        IDictionary<string, object> d => new XElement("dict",
            d.SelectMany(kv => new[] { new XElement("key", kv.Key), ToElement(kv.Value) })),
        IEnumerable<object> list => new XElement("array", list.Select(ToElement)),
        _ => throw new NotSupportedException($"Type plist non géré : {value.GetType()}"),
    };

    static object FromElement(XElement e)
    {
        switch (e.Name.LocalName)
        {
            case "string": return e.Value;
            case "integer": return long.Parse(e.Value.Trim(), CultureInfo.InvariantCulture);
            case "real": return double.Parse(e.Value.Trim(), CultureInfo.InvariantCulture);
            case "true": return true;
            case "false": return false;
            case "data": return Convert.FromBase64String(string.Concat(e.Value.Where(c => !char.IsWhiteSpace(c))));
            case "date": return e.Value;
            case "array": return e.Elements().Select(FromElement).ToList();
            case "dict":
                var result = new Dictionary<string, object>();
                var items = e.Elements().ToList();
                for (int i = 0; i + 1 < items.Count; i += 2)
                    result[items[i].Value] = FromElement(items[i + 1]);
                return result;
            default: throw new InvalidDataException($"Élément plist inconnu : {e.Name}");
        }
    }

    sealed class Utf8StringWriter(StringBuilder sb) : StringWriter(sb)
    {
        public override Encoding Encoding => Encoding.UTF8;
    }
}
