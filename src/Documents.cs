using System.IO.Compression;
using System.Xml;
using UglyToad.PdfPig;
using UglyToad.PdfPig.DocumentLayoutAnalysis.TextExtractor;

namespace LocalAI;

public static class Documents {
    const int MaxText=64000;
    public const int MaxBytes=16*1024*1024;
    public const string Extensions="txt md markdown rst csv tsv json jsonl xml xaml yaml yml html htm css scss less js jsx mjs cjs ts tsx py pyw c h hpp hxx cpp cxx cc cs java kt kts sql go rs rb php swift lua sh bash ps1 bat cmd toml ini cfg conf log env gitignore csproj sln vb fs r dart scala vue svelte tex gradle properties dockerfile pas asm ipynb graphql proto zig pl tcl gd luau pdf docx";
    public static bool Accept(string name){
        var ext=Path.GetExtension(name).TrimStart('.').ToLowerInvariant();
        return ext.Length>0 && Extensions.Split(' ').Contains(ext) || Path.GetFileName(name).ToLowerInvariant() is "dockerfile" or "makefile" or "readme" or "license";
    }
    public static string Decode(byte[] bytes,out Encoding enc){
        int skip=0;
        enc=new UTF8Encoding(false,true);
        foreach(var e in new Encoding[]{new UTF32Encoding(false,true,true),new UTF32Encoding(true,true,true),new UnicodeEncoding(false,true,true),new UnicodeEncoding(true,true,true),new UTF8Encoding(true,true)}){
            if(bytes.AsSpan().StartsWith(e.GetPreamble())){enc=e;skip=e.GetPreamble().Length;break;}
        }
        string s;
        try { s=enc.GetString(bytes,skip,bytes.Length-skip); }
        catch(DecoderFallbackException) when(skip==0){
            enc=Encoding.GetEncoding(1251,EncoderFallback.ExceptionFallback,DecoderFallback.ExceptionFallback);
            s=enc.GetString(bytes);
        }
        if(s.Any(c=>char.IsControl(c) && c is not ('\t' or '\r' or '\n' or '\f'))) throw new InvalidDataException("Похоже на двоичный файл или неизвестную кодировку.");
        return s;
    }
    public static Attachment Read(string path){
        if(!Accept(path)) throw new InvalidDataException("Формат файла не поддерживается.");
        using var s=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.Read);
        if(s.Length>MaxBytes) throw new InvalidDataException("Размер файла превышает 16 МиБ.");
        var text=new StringBuilder();
        var ext=Path.GetExtension(path).ToLowerInvariant();
        bool cut=false;
        if(ext==".pdf"){
            using var pdf=PdfDocument.Open(s);
            foreach(var page in pdf.GetPages()){
                text.AppendLine(ContentOrderTextExtractor.GetText(page));
                if(text.Length>MaxText || page.Number>=200){cut=page.Number<pdf.NumberOfPages;break;}
            }
        }else if(ext==".docx"){
            using var zip=new ZipArchive(s,ZipArchiveMode.Read);
            var xml=zip.GetEntry("word/document.xml") ?? throw new InvalidDataException("Нет текста документа DOCX.");
            if(xml.Length>32*1024*1024) throw new InvalidDataException("Слишком большой документ DOCX.");
            using var reader=XmlReader.Create(xml.Open(),new XmlReaderSettings{DtdProcessing=DtdProcessing.Prohibit,XmlResolver=null,MaxCharactersInDocument=32*1024*1024});
            bool word=false;
            while(reader.Read() && text.Length<=MaxText){
                if(reader.NodeType==XmlNodeType.Element){
                    word=reader.LocalName=="t";
                    if(reader.LocalName is "br" or "cr") text.AppendLine();
                    if(reader.LocalName=="tab") text.Append('\t');
                }
                if(reader.NodeType==XmlNodeType.EndElement && reader.LocalName=="p") text.AppendLine();
                if(word && reader.NodeType==XmlNodeType.Text) text.Append(reader.Value);
            }
        }else{
            byte[] data=new byte[s.Length];s.ReadExactly(data);
            text.Append(Decode(data,out _));
        }
        var result=text.ToString();
        if(string.IsNullOrWhiteSpace(result)) throw new InvalidDataException("Нет доступного текста. Распознавание сканов не поддерживается.");
        return new(Path.GetFileName(path),result[..Math.Min(result.Length,MaxText)],cut || result.Length>MaxText);
    }
}
