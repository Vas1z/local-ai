using System.Text.RegularExpressions;
using System.Windows.Documents;

namespace LocalAI;

static class CodeHighlight {
    const string Strings = @"(?<String>""(?:\\.|[^""\\\r\n])*""|'(?:\\.|[^'\\\r\n])*')";
    const string Number = @"(?<Number>(?<![\w$#])(?:0[xX][0-9a-fA-F]+|\d+(?:\.\d+)?(?:[eE][+-]?\d+)?)(?![\w-]))";
    const string BlockComment = @"/\*[\s\S]*?(?:\*/|\z)";
    const string SlashComment = @"//[^\r\n]*";
    static readonly string[] Groups = ["Comment","String","Number","Keyword","Name","Property","Variable"];
    static readonly Dictionary<string,Regex> Patterns = new(){
        ["html"]=Build(
            @"(?<Comment><!--[\s\S]*?(?:-->|\z))",
            @"(?<Name></?!?[\w:-]+|/?>)",
            @"(?<Property>[\w:-]+(?=\s*=))",
            @"(?<String>""[^""]*""|'[^']*')"),
        ["css"]=Build(
            Comment(BlockComment), Strings,
            @"(?<Keyword>@[\w-]+|!important\b)",
            @"(?<Property>[\w-]+(?=\s*:[^{}]*[;}]))",
            @"(?<Name>[.#][a-zA-Z_][\w-]*(?=[^{};]*\{))",
            @"(?<Number>#[0-9a-fA-F]{3,8}\b|\d+(?:\.\d+)?(?:px|rem|em|vh|vw|s|%)?)"),
        ["python"]=Build(
            @"(?<String>""""""[\s\S]*?(?:""""""|\z)|'''[\s\S]*?(?:'''|\z))",
            Comment(@"#[^\r\n]*"), Strings, Number,
            Words("and as assert async await break case class continue def del elif else except False finally for from global if import in is lambda match None nonlocal not or pass raise return True try while with yield"),
            @"(?<Name>\b[A-Za-z_]\w*(?=\s*\())"),
        ["php"]=Build(
            Comment(BlockComment+"|"+SlashComment+@"|\#(?!\[)[^\r\n]*"), Strings, Number,
            @"(?<Keyword><\?(?:php|=)?|\?>)",
            @"(?<Variable>\$[A-Za-z_]\w*)",
            Words("abstract as break case catch class const continue default do echo else elseif enum extends false final finally fn for foreach function if implements include include_once interface match namespace new null private protected public readonly require require_once return static switch throw trait true try use var while yield"),
            @"(?<Name>\b[A-Za-z_]\w*(?=\s*\())"),
        ["javascript"]=Build(
            Comment(BlockComment+"|"+SlashComment),
            @"(?<String>`(?:\\.|[^`\\])*`)", Strings, Number,
            Words("async await break case catch class const continue debugger default delete do else export extends false finally for from function if import in instanceof let new null of return static super switch this throw true try typeof undefined var void while yield"),
            @"(?<Name>\b[A-Za-z_$][\w$]*(?=\s*\())")
    };
    static string Comment(string pattern)=>"(?<Comment>"+pattern+")";
    static string Words(string list)=>@"(?<Keyword>\b(?:"+list.Replace(' ','|')+@")\b)";
    static Regex Build(params string[] patterns)=>new(string.Join('|',patterns),RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(80));

    public static string Language(string header){
        var name=(header??"").Trim().Split([' ','\t'],2)[0].ToLowerInvariant();
        return name switch{"htm" or "html5"=>"html","py" or "python3"=>"python","js" or "mjs" or "cjs"=>"javascript",_=>name};
    }
    public static string Title(string language)=>language switch {
        "html"=>"HTML","css"=>"CSS","python"=>"Python","php"=>"PHP","javascript"=>"JavaScript",""=>"Код",_=>language
    };
    public static void ApplyTheme(bool light){
        string palette=light?"526075 216338 9B4217 6334A3 175B99 805300 934563":
            "9CAAC0 A6E3A1 FAB387 CBA6F7 89B4FA F9E2AF F5A9CB";
        var colors=palette.Split(' ');
        for(int i=0;i<Groups.Length;i++){
            var brush=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+colors[i]));
            brush.Freeze();
            Application.Current.Resources["Code"+Groups[i]]=brush;
        }
    }
    public static void AddRuns(InlineCollection target,string text,string language){
        if(!Patterns.TryGetValue(language,out var regex) || text.Length>64000){
            target.Add(new Run(text));return;
        }
        var runs=new List<Run>();
        int offset=0;
        try{
            foreach(Match match in regex.Matches(text)){
                if(match.Index>offset)runs.Add(new Run(text[offset..match.Index]));
                var run=new Run(match.Value);
                foreach(var group in Groups){
                    if(!match.Groups[group].Success)continue;
                    run.SetResourceReference(TextElement.ForegroundProperty,"Code"+group);
                    break;
                }
                runs.Add(run);
                offset=match.Index+match.Length;
            }
        }catch(RegexMatchTimeoutException){
            target.Add(new Run(text));return;
        }
        if(offset<text.Length)runs.Add(new Run(text[offset..]));
        target.AddRange(runs);
    }
}
