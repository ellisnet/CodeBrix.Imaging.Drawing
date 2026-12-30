using System.Xml;

namespace CodeBrix.Imaging.Drawing.NoSkia.Svg.Model.Services;

// <summary>
// Reads the same as another reader, but does not tell the address the document comes from. The parser reads the files of
// a document's <c>@import</c> rules only when it knows that address.
// </summary>
internal sealed class XmlReaderWithoutBaseUri : XmlReader, IXmlLineInfo
{
    private readonly XmlReader _reader;

    public XmlReaderWithoutBaseUri(XmlReader reader) => _reader = reader;

    public override string BaseURI => string.Empty;

    public override XmlReaderSettings Settings => _reader.Settings;

    public override int AttributeCount => _reader.AttributeCount;

    public override bool CanReadBinaryContent => _reader.CanReadBinaryContent;

    public override bool CanReadValueChunk => _reader.CanReadValueChunk;

    public override bool CanResolveEntity => _reader.CanResolveEntity;

    public override int Depth => _reader.Depth;

    public override bool EOF => _reader.EOF;

    public override bool HasAttributes => _reader.HasAttributes;

    public override bool HasValue => _reader.HasValue;

    public override bool IsDefault => _reader.IsDefault;

    public override bool IsEmptyElement => _reader.IsEmptyElement;

    public override string LocalName => _reader.LocalName;

    public override string Name => _reader.Name;

    public override string NamespaceURI => _reader.NamespaceURI;

    public override XmlNameTable NameTable => _reader.NameTable;

    public override XmlNodeType NodeType => _reader.NodeType;

    public override string Prefix => _reader.Prefix;

    public override char QuoteChar => _reader.QuoteChar;

    public override ReadState ReadState => _reader.ReadState;

    public override string Value => _reader.Value;

    public override string XmlLang => _reader.XmlLang;

    public override XmlSpace XmlSpace => _reader.XmlSpace;

    public int LineNumber => (_reader as IXmlLineInfo)?.LineNumber ?? 0;

    public int LinePosition => (_reader as IXmlLineInfo)?.LinePosition ?? 0;

    public bool HasLineInfo() => (_reader as IXmlLineInfo)?.HasLineInfo() ?? false;

    public override string GetAttribute(int i) => _reader.GetAttribute(i);

    public override string GetAttribute(string name) => _reader.GetAttribute(name);

    public override string GetAttribute(string name, string namespaceURI) => _reader.GetAttribute(name, namespaceURI);

    public override string LookupNamespace(string prefix) => _reader.LookupNamespace(prefix);

    public override bool MoveToAttribute(string name) => _reader.MoveToAttribute(name);

    public override bool MoveToAttribute(string name, string ns) => _reader.MoveToAttribute(name, ns);

    public override void MoveToAttribute(int i) => _reader.MoveToAttribute(i);

    public override bool MoveToElement() => _reader.MoveToElement();

    public override bool MoveToFirstAttribute() => _reader.MoveToFirstAttribute();

    public override bool MoveToNextAttribute() => _reader.MoveToNextAttribute();

    public override bool Read() => _reader.Read();

    public override bool ReadAttributeValue() => _reader.ReadAttributeValue();

    public override void ResolveEntity() => _reader.ResolveEntity();
}
