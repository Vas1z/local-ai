using System.Windows.Threading;
using System.Windows.Input;
using Forms=System.Windows.Forms;
using Microsoft.Win32;

namespace LocalAI;
public static class Program {
    [STAThread]
    public static void Main(){
        try{
            Directory.SetCurrentDirectory(AppContext.BaseDirectory);
            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            foreach(string d in new[]{"data/chats","data/settings","logs","models"}) Directory.CreateDirectory(d);
            var key=Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(AppContext.BaseDirectory.ToUpperInvariant())));
            using var show=new EventWaitHandle(false,EventResetMode.AutoReset,@"Local\LocalAI-"+key,out var first);
            if(!first){show.Set();return;}
            using var single=new FileStream("data/settings/session.lock",FileMode.OpenOrCreate,FileAccess.Write,FileShare.None,1,FileOptions.DeleteOnClose);
            var app=new Application{ShutdownMode=ShutdownMode.OnExplicitShutdown};
            app.Resources.MergedDictionaries.Add(new ResourceDictionary{Source=new Uri("/LocalAI;component/Styles.xaml",UriKind.Relative)});
            app.DispatcherUnhandledException+=(_,a)=>{a.Handled=true;MessageBox.Show(Store.Error(a.Exception),"Local AI");};
            var s=Settings.Load(out var warning);
            Theme(s);
            var window=new MainWindow(s,warning);
            var listener=ThreadPool.RegisterWaitForSingleObject(show,(_,_)=>window.Dispatcher.InvokeAsync(window.Restore),null,-1,false);
            try{app.Run(window);}finally{listener.Unregister(null);}
        }catch(Exception e){MessageBox.Show("Не удалось запустить Local AI. Проверьте права на запись и не запущена ли другая копия.\n"+Store.Error(e),"Local AI");}
    }
    public static void Theme(Settings s){
        string[] names=["Base","Side","Card","Control","Line","Ink","Muted","Accent","Selected","Code"];
        var colors=(s.theme=="light"?"FFFFFF F4F5FA F9FAFC E8EBF3 DCE0EB 202432 596477 5651CC E3E3FD EEF0F6":
           "181A20 121419 21242C 2C303B 343945 F1F2F7 A5AEC1 655DD9 323452 101217").Split();
        for(int i=0;i<names.Length;i++) Application.Current.Resources[names[i]]=new SolidColorBrush((Color)ColorConverter.ConvertFromString("#"+colors[i]));
        CodeHighlight.ApplyTheme(s.theme=="light");
    }
}
public partial class MainWindow:Window {
    readonly Engine engine=new();
    readonly CancellationTokenSource life=new();
    readonly DispatcherTimer timer=new(){Interval=TimeSpan.FromMilliseconds(125)};
    readonly List<Attachment> pending=new();
    readonly Forms.NotifyIcon tray=new();
    partial void CheckWindow();
    Settings settings;
    Chat chat;
    Entry active;
    CancellationTokenSource generating;
    Conversation current;
    string status="Запуск";
    string[] models=[];
    bool switching,quitting,loading;
    int shown=24;
    RichTextBox stream;
    TextBlock note;
    string renderedStream;
    DateTime nextStreamRender;
    DateTime nextSample;
    string resources="";
    public MainWindow(Settings config,string warning){
        settings=config;
        InitializeComponent();
        Width=Math.Min(Width,SystemParameters.WorkArea.Width);
        Height=Math.Min(Height,SystemParameters.WorkArea.Height);
        tray.Icon=System.Drawing.Icon.ExtractAssociatedIcon(Environment.ProcessPath);
        tray.Text="Local AI";
        tray.ContextMenuStrip=new Forms.ContextMenuStrip();
        void Item(string text,Action a)=>tray.ContextMenuStrip.Items.Add(text,null,(_,_)=>Dispatcher.InvokeAsync(a));
        Item("Открыть приложение",Restore);
        Item("Новый чат",()=>{Restore();Create();});
        Item("Настройки",()=>{Restore();Configure();});
        Item("Завершить работу",Exit);
        tray.DoubleClick+=(_,_)=>Dispatcher.InvokeAsync(Restore);
        tray.Visible=true; PreviewKeyDown+=(_,e)=>{if(e.Key==Key.Q && Keyboard.Modifiers==ModifierKeys.Control){e.Handled=true;Exit();}};
        Closing+=(_,e)=>{
            if(quitting)return;
            if(settings.minimize_to_tray){e.Cancel=true;Hide();}
            else{e.Cancel=true;Dispatcher.InvokeAsync(Exit);}
        };
        Application.Current.SessionEnding+=(_,_)=>Exit();
        NewChat.Click+=(_,_)=>Create();
        Chats.SelectionChanged+=(_,_)=>{
            if(!switching && Chats.SelectedItem is Header h && h.Id!=chat?.Id)
                try{SelectChat(Chat.Read(h.Id));}catch(Exception e){Warn(Store.Error(e));RefreshList();}
        };
        Models.SelectionChanged+=(_,_)=>{
            if(!switching && Models.SelectedItem is string m){settings.default_model=m;status="Готово";}
        };
        Preferences.Click+=(_,_)=>Configure();
        Retry.Click+=async(_,_)=>await Connect();
        Folder.Click+=(_,_)=>PickFolder();
        PickWorkspace.Click+=(_,_)=>PickFolder();
        SaveCode.Click+=(_,_)=>{
            if(!ProjectFiles.Command(Input.Text.Trim())) Input.Text="/file "+Input.Text;
            Input.CaretIndex=Input.Text.Length;
            Input.Focus();
        };
        RemoveFolder.Click+=(_,_)=>Choose(null);
        Attach.Click+=async(_,_)=>{
            var dlg=new OpenFileDialog{Multiselect=true,Filter="Текст и документы|"+string.Join(';',Documents.Extensions.Split().Select(x=>"*."+x))+"|Все файлы|*.*"};
            if(dlg.ShowDialog(this)==true) await AddFiles(dlg.FileNames);
        };
        PreviewDragOver+=(_,e)=>{if(e.Data.GetDataPresent(DataFormats.FileDrop)){e.Effects=DragDropEffects.Copy;e.Handled=true;}};
        PreviewDrop+=async(_,e)=>{if(e.Data.GetData(DataFormats.FileDrop) is string[] paths){e.Handled=true;await AddFiles(paths);}};
        Input.TextChanged+=(_,_)=>{Hint.Visibility=Input.Text.Length==0?Visibility.Visible:Visibility.Collapsed;Controls();};
        Input.PreviewKeyDown+=async(_,e)=>{
            if(e.Key!=Key.Enter)return;
            e.Handled=true;
            if(Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)){NewLine();return;}
            if(!e.IsRepeat && Send.IsEnabled) await Submit(false);
        };
        Send.Click+=async(_,_)=>await Submit(false);
        Stop.Click+=(_,_)=>generating?.Cancel();
        timer.Tick+=(_,_)=>Tick();timer.Start();
        Loaded+=async(_,_)=>{
            var list=Store.List();
            var recent=File.Exists("data/settings/recent")?File.ReadAllText("data/settings/recent"):"";
            var top=list.FirstOrDefault(x=>x.Id==recent)??list.FirstOrDefault();
            try{if(top!=null)SelectChat(Chat.Read(top.Id));else Create();}
            catch(Exception e){Warn(Store.Error(e));Create();}
            if(warning!=null) Warn(warning);
            Input.Focus();await Connect();CheckWindow();
        };
    }
    void NewLine(){
        int pos=Input.SelectionStart;
        Input.SelectedText=Environment.NewLine;
        Input.Select(pos+Environment.NewLine.Length,0);
        int line=Input.GetLineIndexFromCharacterIndex(Input.CaretIndex);
        if(line>=0) Input.ScrollToLine(line);
    }
    internal void Restore(){if(quitting)return;Show();if(WindowState==WindowState.Minimized) WindowState=WindowState.Normal;Activate();Input.Focus();}
    void Exit(){
        if(quitting)return;quitting=true;
        timer.Stop();generating?.Cancel();life.Cancel();
        if(active!=null){active.Note+="Прервано при выходе.";try{chat.Save();}catch{}}
        tray.Visible=false;tray.Dispose();engine.Dispose();Application.Current.Shutdown();
    }
    void Warn(string text,bool retry=false){
        AlertText.Text=text;Alert.Visibility=Visibility.Visible;Retry.Visibility=retry?Visibility.Visible:Visibility.Collapsed;
    }
    void Dismiss(object sender,RoutedEventArgs e)=>Alert.Visibility=Visibility.Collapsed;
    async Task Connect(){
        if(generating!=null)return;
        status="Запуск";models=[];Controls();Retry.IsEnabled=false;
        try{
            await PortableModel.Prepare(new Progress<int>(p=>status=$"Подготовка Qwen3 1.7B · {p}%"),life.Token);
            models=await engine.Start(life.Token);
            if(models.Length==0) throw new IOException("Хранилище models пусто. Проверьте комплектность сборки.");
            if(!models.Contains(settings.default_model)){
                settings.default_model=models[0];Warn("Модель из настроек не найдена. Выбрана "+models[0]);
            }else if(Retry.IsVisible) Alert.Visibility=Visibility.Collapsed;
            switching=true;Models.ItemsSource=models;Models.SelectedItem=settings.default_model;switching=false;
            status="Готово";
        }catch(Exception e){status="Недоступно";Warn("Не удалось подключиться. "+Store.Error(e),true);}
        finally{Retry.IsEnabled=true;Controls();}
    }
    void Tick(){
        if(DateTime.UtcNow>=nextSample){
            nextSample=DateTime.UtcNow.AddSeconds(1);
            var m=engine.Measure();resources=$"ОЗУ {m.ram:N0} МиБ    ЦП {m.cpu:F1}%";
            if(models.Length>0 && !engine.Alive){models=[];status="Остановлено";Warn("Ollama остановлена. Проверьте память.",true);Controls();}
        }else if(active==null)return;
        if(active!=null && stream!=null){
            bool follow=Timeline.ScrollableHeight-Timeline.VerticalOffset<55;
            if(renderedStream!=active.Text && DateTime.UtcNow>=nextStreamRender){
                renderedStream=active.Text;
                nextStreamRender=DateTime.UtcNow.AddMilliseconds(250);
                FillDocument(stream.Document,active);
                if(follow)Timeline.ScrollToEnd();
            }
            note.Text=active.Note;
        }
        var speed=current?.Rate>0?$"{current.Rate:F1} ток/с   {current.Tokens} ток.":"— ток/с   — ток.";
        Stats.Text=$"{settings.default_model}   ·   {status}     {speed}   {current?.Time.Elapsed.TotalSeconds??0:F1} с     {resources}";
        ActionText.Text=active==null?"":status+"…";
    }
    void Controls(){
        bool idle=generating==null && !loading;
        SaveCode.IsEnabled=idle;
        PickWorkspace.IsEnabled=idle;
        Chats.IsEnabled=Folder.IsEnabled=RemoveFolder.IsEnabled=NewChat.IsEnabled=Attach.IsEnabled=Models.IsEnabled=Preferences.IsEnabled=idle;
        Send.IsEnabled=idle && models.Length>0 && (!string.IsNullOrWhiteSpace(Input.Text)||pending.Count>0);
        Send.Visibility=generating==null?Visibility.Visible:Visibility.Collapsed;
        Stop.Visibility=generating==null?Visibility.Collapsed:Visibility.Visible;
    }
    void RefreshList(){
        switching=true;
        var list=Store.List();Chats.ItemsSource=list;
        Chats.SelectedItem=list.FirstOrDefault(h=>h.Id==chat?.Id);Chats.ScrollIntoView(Chats.SelectedItem);
        switching=false;
    }
    void Create(){
        if(generating!=null || loading)return;
        var c=new Chat();c.Save();SelectChat(c);
    }
    void SelectChat(Chat c){
        chat=c;shown=24;current=null;
        File.WriteAllText("data/settings/recent",chat.Id);
        pending.Clear();Input.Clear();ShowFiles();ShowFolder();RefreshList();Render();Controls();Input.Focus();
    }
    bool PickFolder(){
        var dlg=new OpenFolderDialog{Title="Рабочая папка этого чата"};
        if(chat.Root!=null && Directory.Exists(chat.Root))dlg.InitialDirectory=chat.Root;
        if(dlg.ShowDialog(this)!=true)return false;
        Choose(dlg.FolderName);
        return chat.Root!=null;
    }
    void Choose(string path){
        try{chat.SetFolder(path);chat.Save();ShowFolder();}
        catch(Exception e){Warn(Store.Error(e));}
    }
    void ShowFolder(){
        FolderName.Text=chat.Root??"Выберите папку для файлов проекта";
        FolderName.ToolTip=chat.Root;
        Folder.Content=chat.Root==null?"Выбрать папку":"Сменить";
        PickWorkspace.ToolTip=chat.Root??"Выбрать рабочую папку для файлов ИИ";
        Folder.ToolTip=chat.Root??"Рабочая папка для этого чата";
        RemoveFolder.Visibility=chat.Root==null?Visibility.Collapsed:Visibility.Visible;
    }
    async Task AddFiles(string[] paths){
        if(loading || generating!=null)return;
        loading=true;Controls();
        var errors=new List<string>();
        try{
            foreach(var path in paths){
                if(pending.Count>=10){errors.Add("До 10 вложений за раз.");break;}
                try{
                    var f=await Task.Run(()=>Documents.Read(path));
                    pending.Add(f);
                    if(f.Cut)errors.Add(f.Name+" — извлечена только часть текста.");
                }catch(Exception e){errors.Add(Path.GetFileName(path)+" — "+Store.Error(e));}
            }
            if(pending.Sum(f=>Encoding.UTF8.GetByteCount(f.Text))>settings.model_options.num_ctx/2)
                errors.Add("Большие вложения могут быть обрезаны по размеру контекста.");
            if(errors.Count>0)Warn(string.Join("\n",errors));
        }finally{loading=false;ShowFiles();Input.Focus();}
    }
    void ShowFiles(){
        Files.Children.Clear();
        foreach(var f in pending){
            var b=Btn(f.Name+"   ×",()=>{pending.Remove(f);ShowFiles();});
            b.ToolTip="Убрать вложение";Files.Children.Add(b);
        }
        Controls();
    }
    async Task Submit(bool repeat){
        if(generating!=null||loading||models.Length==0)return;
        var request=repeat?chat.Items.LastOrDefault(x=>x.Role=="user")?.Text:Input.Text.Trim();
        if(chat.Root==null && ProjectFiles.Command(request) && !PickFolder())return;
        if(repeat){
            if(chat.Items.LastOrDefault()?.Role!="assistant")return;
            chat.Items.RemoveAt(chat.Items.Count-1);
        }else{
            if(!Send.IsEnabled)return;
            var text=Input.Text.Trim();
            if(text.Length==0)text="Проанализируй вложения.";
            if(chat.Items.Count==0 && chat.Title=="Новый чат"){
                var heading=text.Split('\n',2)[0].Trim();
                chat.Title=heading[..Math.Min(45,heading.Length)];
            }
            chat.Items.Add(new Entry{Role="user",Text=text,Files=pending.ToList()});
            pending.Clear();Input.Clear();ShowFiles();
        }
        active=new Entry{Role="assistant"};chat.Items.Add(active);
        generating=new();current=new(engine);Controls();
        try{
            chat.Save();RefreshList();Render();
            await current.Generate(settings,chat,active,x=>status=x,proposal=>Dispatcher.InvokeAsync(()=>Confirm(proposal)).Task,generating.Token);
            status="Готово";
        }catch(OperationCanceledException){active.Note+="Остановлено.";status="Остановлено";}
        catch(Exception e){status="Ошибка";active.Note+=Store.Error(e);}
        finally{
            generating.Dispose();generating=null;active=null;
            if(!quitting){Controls();Render();Input.Focus();chat.Save();}
        }
    }
}

