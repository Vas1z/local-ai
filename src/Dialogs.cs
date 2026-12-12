using System.Globalization;
namespace LocalAI;
public partial class MainWindow {
    Brush B(string key)=>(Brush)FindResource(key);
    TextBlock Label(string text,double size=14,string brush="Ink")=>new(){Text=text,Foreground=B(brush),FontSize=size,TextWrapping=TextWrapping.Wrap,Margin=new Thickness(0,4,0,5)};
    Button Btn(string name,Action action,bool primary=false){
        var b=new Button{Content=name,FontSize=13,Padding=new Thickness(11,6,11,6),Margin=new Thickness(0,2,6,2)};
        if(primary){b.Background=B("Accent");b.Foreground=Brushes.White;}
        b.Click+=(_,_)=>action();return b;
    }
    (Window,StackPanel,StackPanel) Dialog(string title,int width,int height){
        var panel=new DockPanel{Margin=new Thickness(21,15,16,15)};
        var body=new StackPanel{Margin=new Thickness(0,0,10,0)};
        var actions=new StackPanel{Orientation=Orientation.Horizontal,HorizontalAlignment=HorizontalAlignment.Right,Margin=new Thickness(0,12,0,0)};
        DockPanel.SetDock(actions,Dock.Bottom);panel.Children.Add(actions);
        panel.Children.Add(new ScrollViewer{Content=body,VerticalScrollBarVisibility=ScrollBarVisibility.Auto});
        var w=new Window{Owner=this,Title=title,Content=panel,Width=width,Height=Math.Min(height,SystemParameters.WorkArea.Height),
            Background=B("Base"),Foreground=B("Ink"),FontSize=14,MinWidth=405,MinHeight=180,
            WindowStartupLocation=WindowStartupLocation.CenterOwner,ShowInTaskbar=false};
        var cancel=Btn("Отмена",()=>w.DialogResult=false);cancel.IsCancel=true;actions.Children.Add(cancel);
        return (w,body,actions);
    }
    bool Confirm(Proposal p){
        if(!IsVisible)Restore();
        var (w,body,buttons)=Dialog("Подтверждение изменения",730,p.Before==null && p.After==null?255:625);
        body.Children.Add(Label(p.Action,21));body.Children.Add(Label(p.PathName,14,"Muted"));
        void ShowText(string caption,string text){
            if(text==null)return;
            body.Children.Add(Label(caption));
            body.Children.Add(new TextBox{Text=text,IsReadOnly=true,MaxHeight=p.Before==null?350:175,MinHeight=55,TextWrapping=TextWrapping.Wrap,
                VerticalScrollBarVisibility=ScrollBarVisibility.Auto,FontFamily=new FontFamily("Consolas")});
        }
        ShowText("Сейчас",p.Before);ShowText("После изменения",p.After);
        buttons.Children.Add(Btn(p.Action.StartsWith("Удалить")?"Удалить":"Применить",()=>w.DialogResult=true,true));
        return w.ShowDialog()==true;
    }
    void Manage(object sender,RoutedEventArgs e){
        if(generating!=null)return;
        var h=(Header)((Button)sender).DataContext;
        if(h.Id!=chat.Id)SelectChat(Chat.Read(h.Id));
        var (w,body,buttons)=Dialog("Управление чатом",500,236);
        body.Children.Add(Label("Название чата"));
        var field=new TextBox{Text=chat.Title,MaxLength=100};body.Children.Add(field);
        void Change(bool delete){
            if(MessageBox.Show(w,delete?"Удалить этот чат без возможности восстановления?":"Удалить все сообщения чата?","Local AI",MessageBoxButton.YesNo,MessageBoxImage.Question,MessageBoxResult.No)!=MessageBoxResult.Yes)return;
            w.Close();
            if(delete){
                File.Delete(chat.PathName);var first=Store.List().FirstOrDefault();
                if(first!=null)SelectChat(Chat.Read(first.Id));else Create();
            }else{chat.Items.Clear();chat.Save();SelectChat(chat);}
        }
        var group=new StackPanel{Orientation=Orientation.Horizontal,Margin=new Thickness(0,10,0,0)};
        group.Children.Add(Btn("Очистить историю",()=>Change(false)));group.Children.Add(Btn("Удалить чат",()=>Change(true)));
        body.Children.Add(group);
        var save=Btn("Сохранить",()=>{
            if(field.Text.Trim().Length==0)return;
            chat.Title=field.Text.Trim();chat.Save();RefreshList();w.Close();
        },true);save.IsDefault=true;buttons.Children.Add(save);
        w.ShowDialog();
    }
    void Configure(){
        if(generating!=null || loading || !IsEnabled)return;
        var (w,body,buttons)=Dialog("Настройки Local AI",580,650);
        var list=new ComboBox{ItemsSource=models.Append(settings.default_model).Distinct().ToArray()};
        var theme=new ComboBox{ItemsSource=new[]{"Тёмная","Светлая"}};
        var think=new CheckBox{Content="Режим рассуждения",Foreground=B("Ink"),Margin=new Thickness(0,14,0,5)};
        var prompt=new TextBox{TextWrapping=TextWrapping.Wrap,AcceptsReturn=true,Height=138,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
        body.Children.Add(Label("Модель"));body.Children.Add(list);
        body.Children.Add(Label("Тема"));body.Children.Add(theme);body.Children.Add(think);
        body.Children.Add(Label("Модель тратит часть токенов на обдумывание ответа.",12,"Muted"));
        body.Children.Add(Label("Системный промпт"));body.Children.Add(prompt);
        var advanced=new StackPanel();
        var expander=new Expander{Header="Дополнительные параметры",Foreground=B("Ink"),Content=advanced,Margin=new Thickness(0,14,0,6)};
        body.Children.Add(expander);
        var fields=new Dictionary<string,TextBox>();
        void Field(string key,string name,string hint){
            var row=new DockPanel{Margin=new Thickness(0,8,2,0)};
            var input=new TextBox{Width=95,VerticalAlignment=VerticalAlignment.Center};
            fields[key]=input;DockPanel.SetDock(input,Dock.Right);row.Children.Add(input);
            var col=new StackPanel();col.Children.Add(Label(name));col.Children.Add(Label(hint,12,"Muted"));row.Children.Add(col);advanced.Children.Add(row);
        }
        Field("temperature","Температура","Случайность ответа, от 0 до 2.");
        Field("top_p","Top P","Доля суммарной вероятности вариантов, 0–1.");
        Field("top_k","Top K","Число наиболее вероятных вариантов, 0–1000.");
        Field("repeat_penalty","Штраф за повторы","От 0 до 3. При 1 штраф отключён.");
        Field("num_ctx","Размер контекста","1024–131072 токена. Большие окна требуют больше ОЗУ.");
        Field("num_predict","Лимит ответа","От 1 до 131072 токенов за один запрос.");
        Field("num_thread","Потоки процессора","0 — автоматически, вручную до 256.");
        Field("seed","Seed","Начальное число. −1 — случайное.");
        Field("keep","Удержание модели, мин","0–1440. При 0 выгружается сразу после ответа.");
        list.SelectionChanged+=async(_,_)=>{
            string m=(string)list.SelectedItem;
            think.IsEnabled=false;
            try{var cap=await engine.Features(m,life.Token);if(m==(string)list.SelectedItem)think.IsEnabled=cap.thinking;}catch{}
        };
        var draft=JsonSerializer.Deserialize<Settings>(JsonSerializer.Serialize(settings));
        void Fill(Settings s){
            list.SelectedItem=models.Contains(s.default_model)?s.default_model:settings.default_model;
            theme.SelectedIndex=s.theme=="dark"?0:1;think.IsChecked=s.think;prompt.Text=s.system_prompt;
            var node=JsonSerializer.SerializeToNode(s.model_options);
            foreach(var pair in fields)pair.Value.Text=pair.Key=="keep"?s.keep_minutes.ToString():node[pair.Key].ToString();
        }
        Fill(draft);
        buttons.Children.Insert(0,Btn("По умолчанию",()=>Fill(Settings.Defaults())));
        buttons.Children.Add(Btn("Сохранить",()=>{
            try{
                draft.theme=theme.SelectedIndex==0?"dark":"light";draft.default_model=(string)list.SelectedItem;
                draft.think=think.IsChecked==true;draft.system_prompt=prompt.Text;
                var obj=JsonSerializer.SerializeToNode(draft.model_options);
                foreach(var (key,field) in fields){
                    string text=field.Text.Trim().Replace(',','.');
                    if(key=="keep")draft.keep_minutes=int.Parse(text);
                    else if(key is "temperature" or "top_p" or "repeat_penalty")obj[key]=double.Parse(text,CultureInfo.InvariantCulture);
                    else obj[key]=int.Parse(text);
                }
                draft.model_options=obj.Deserialize<Options>();draft.Save();settings=draft;
                Models.SelectedItem=settings.default_model;Program.Theme(settings);ShowFiles();Render();w.Close();
            }catch(Exception err){MessageBox.Show(w,"Проверьте значения полей. "+Store.Error(err),"Настройки");}
        },true));
        w.ShowDialog();
    }
}
