using System.Text;
using System.Xml;

namespace DecisionsGen.Core.Export;

/// <summary>
/// The XML wrapper of a .decObj export (&lt;ExportDescription&gt;): metadata elements plus
/// &lt;Data&gt;, which holds the element's JsonStorage bytes as base64.
/// </summary>
public sealed class DecObjFile
{
    private DecObjFile(XmlDocument xml) => Xml = xml;

    public XmlDocument Xml { get; }
    private XmlElement Root => Xml.DocumentElement ?? throw new InvalidDataException("Export has no root element.");

    public static DecObjFile Load(string path)
    {
        var xml = new XmlDocument();
        xml.Load(path);
        return new DecObjFile(xml);
    }

    public static DecObjFile Parse(string text)
    {
        var xml = new XmlDocument();
        xml.LoadXml(text);
        return new DecObjFile(xml);
    }

    public DecObjFile Clone() => new((XmlDocument)Xml.CloneNode(true));

    /// <summary>Text of a top-level element such as Name, Id, ParentFolderId or PlatformVersion; null if absent.</summary>
    public string? Get(string element) => Root[element]?.InnerText;

    /// <summary>Sets a top-level element that already exists. Missing elements are left alone, as Studio exports vary.</summary>
    public void Set(string element, string value)
    {
        if (Root[element] is { } n) n.InnerText = value;
    }

    public string Name => Get("Name") ?? "";
    public string Id => Get("Id") ?? "";
    public string ShortTypeName => Get("ShortTypeName") ?? "";
    public string PlatformVersion => Get("PlatformVersion") ?? "";

    /// <summary>The decoded JsonStorage bytes. Setting it also updates Size.</summary>
    public byte[] Data
    {
        get => Convert.FromBase64String(Get("Data") ?? throw new InvalidDataException("Export has no <Data> element."));
        set { Set("Size", value.Length.ToString()); Set("Data", Convert.ToBase64String(value)); }
    }

    public void Save(string path) => File.WriteAllBytes(path, ToBytes());

    /// <summary>The export as Studio writes it: indented XML, UTF-8 without BOM.</summary>
    public byte[] ToBytes()
    {
        using var ms = new MemoryStream();
        var settings = new XmlWriterSettings { Indent = true, Encoding = new UTF8Encoding(false) };
        using (var w = XmlWriter.Create(ms, settings)) Xml.Save(w);
        return ms.ToArray();
    }

    public override string ToString() => Encoding.UTF8.GetString(ToBytes());
}
