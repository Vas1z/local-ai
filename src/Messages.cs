using System.Windows.Documents;
using Markdig;
using Md=Markdig.Syntax;
using Mi=Markdig.Syntax.Inlines;

namespace LocalAI;
public partial class MainWindow {
    void Copy(string value){
        try{Clipboard.SetText(value);}catch{Warn("Буфер обмена занят. Повторите копирование.");}
    }
    void Inline(InlineCollection target,Mi.ContainerInline container){
        if(container==null)return;
        foreach(var element in container){
            switch(element){
                case Mi.LiteralInline text:target.Add(new Run(text.Content.ToString()));break;
                case Mi.CodeInline code:target.Add(new Run(code.Content){FontFamily=new FontFamily("Consolas"),Background=B("Selected")});break;
                case Mi.LineBreakInline:target.Add(new LineBreak());break;
                case Mi.ContainerInline inner:
                    Span span=inner is Mi.EmphasisInline em?em.DelimiterCount>1?new Bold():new Italic():new Span();
                    Inline(span.Inlines,inner);target.Add(span);
                    if(inner is Mi.LinkInline link)target.Add(new Run(" ("+link.Url+")"){Foreground=B("Muted")});
                    break;
                default:target.Add(new Run(element.ToString()));break;
            }
        }
    }
    void Blocks(FlowDocument doc,Md.ContainerBlock parent,int level=0,string lead=""){
        if(level>24)return;
        int n=1;
        foreach(var block in parent){
            var para=new Paragraph{Margin=new Thickness(level*10,3,0,6)};
            if(block is Md.CodeBlock code){
                string raw=code.Lines.ToString();
                var header=(code as Md.FencedCodeBlock)?.Info;
                var language=CodeHighlight.Language(header);
                var section=new Section{Background=B("Code"),BorderBrush=B("Line"),BorderThickness=new Thickness(1),
                    Margin=new Thickness(level*10,8,0,9),Padding=new Thickness(0)};
                var row=new DockPanel{LastChildFill=true};
                var button=Btn("Копировать код",()=>Copy(raw));DockPanel.SetDock(button,Dock.Right);row.Children.Add(button);
                var lang=Label(CodeHighlight.Title(language),12,"Muted");lang.Margin=new Thickness(10,8,2,4);row.Children.Add(lang);
                var bar=new Border{Child=row,Background=B("Control"),BorderBrush=B("Line"),BorderThickness=new Thickness(0,0,0,1),Padding=new Thickness(4)};
                section.Blocks.Add(new BlockUIContainer(bar){Margin=new Thickness(0)});
                para.Margin=new Thickness(0);para.Padding=new Thickness(12);para.FontFamily=new FontFamily("Consolas");para.FontSize=14;
                CodeHighlight.AddRuns(para.Inlines,raw,language);
                section.Blocks.Add(para);
                doc.Blocks.Add(section);lead="";continue;
            }else if(block is Md.LeafBlock leaf){
                if(lead!="")para.Inlines.Add(new Run(lead));
                if(leaf.Inline!=null)Inline(para.Inlines,leaf.Inline);
                else para.Inlines.Add(new Run(leaf.Lines.ToString()));
                if(block is Md.HeadingBlock h){para.FontSize=Math.Max(16,24-h.Level*2);para.FontWeight=FontWeights.SemiBold;}
                if(block is Md.ThematicBreakBlock){para.BorderBrush=B("Line");para.BorderThickness=new Thickness(0,1,0,0);}
            }else if(block is Md.ContainerBlock group){
                var prefix=parent is Md.ListBlock list?list.IsOrdered?(n++)+".  ":"•  ":group is Md.QuoteBlock?"│  ":"";
                Blocks(doc,group,level+1,prefix);continue;
            }
            doc.Blocks.Add(para);lead="";
        }
    }
    void FillDocument(FlowDocument doc,Entry entry){
        doc.Blocks.Clear();
        if(entry.Role=="user")doc.Blocks.Add(new Paragraph(new Run(entry.Text)){Margin=new Thickness(0)});
        else try{Blocks(doc,Markdown.Parse(entry.Text));}catch{doc.Blocks.Clear();doc.Blocks.Add(new Paragraph(new Run(entry.Text)));}
    }
    RichTextBox Body(Entry entry){
        var doc=new FlowDocument{PagePadding=new Thickness(0),FontFamily=new FontFamily("Segoe UI"),FontSize=15,
            Foreground=B("Ink"),TextAlignment=TextAlignment.Left};
        FillDocument(doc,entry);
        var box=new RichTextBox(doc){IsDocumentEnabled=true,IsReadOnly=true,BorderThickness=new Thickness(0),Padding=new Thickness(0),
            Background=Brushes.Transparent,VerticalScrollBarVisibility=ScrollBarVisibility.Disabled,IsUndoEnabled=false};
        box.PreviewMouseWheel+=(_,e)=>{Timeline.ScrollToVerticalOffset(Timeline.VerticalOffset-e.Delta);e.Handled=true;};
        return box;
    }
    void Render(bool end=true){
        stream=null;note=null;
        ThreadPanel.Children.Clear();Empty.Visibility=chat.Items.Count==0?Visibility.Visible:Visibility.Collapsed;
        if(chat.Items.Count>shown){
            ThreadPanel.Children.Add(Btn("Показать предыдущие сообщения",()=>{
                double before=Timeline.ExtentHeight;shown+=24;Render(false);Timeline.UpdateLayout();Timeline.ScrollToVerticalOffset(Timeline.ExtentHeight-before);
            }));
        }
        foreach(var m in chat.Items.TakeLast(shown)){
            var panel=new StackPanel();
            bool mine=m.Role=="user";
            var row=new DockPanel();
            if(m!=active){
                var copy=Btn("Копировать",()=>Copy(m.Text));copy.Foreground=B("Muted");copy.Background=Brushes.Transparent;
                DockPanel.SetDock(copy,Dock.Right);row.Children.Add(copy);
                if(!mine && m==chat.Items.Last()){
                    var again=Btn("Повторить",async()=>await Submit(true));again.Foreground=B("Muted");again.Background=Brushes.Transparent;
                    DockPanel.SetDock(again,Dock.Right);row.Children.Add(again);
                }
            }
            var who=Label(mine?"Вы":"Local AI",14);who.FontWeight=FontWeights.SemiBold;
            row.Children.Add(who);panel.Children.Add(row);
            if(m.Files.Count>0)panel.Children.Add(Label(string.Join("   ·   ",m.Files.Select(f=>f.Name)),13,"Muted"));
            if(m==active){
                stream=Body(m);renderedStream=m.Text;nextStreamRender=DateTime.MinValue;
                panel.Children.Add(stream);note=Label(m.Note,12,"Muted");panel.Children.Add(note);
            }else{
                if(m.Text.Length>0)panel.Children.Add(Body(m));
                if(!string.IsNullOrEmpty(m.Note))panel.Children.Add(Label(m.Note,12,"Muted"));
            }
            ThreadPanel.Children.Add(new Border{Child=panel,Padding=new Thickness(15,9,10,14),Margin=new Thickness(0,0,0,10),
                Background=mine?B("Card"):Brushes.Transparent,CornerRadius=new CornerRadius(12)});
        }
        if(end)Timeline.ScrollToEnd();
    }
}
