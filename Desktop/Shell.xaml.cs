using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
namespace Mellow;
public partial class Shell:Window {
    readonly Client api=new();
    static string Images=>Path.Combine(AppContext.BaseDirectory,"Images");
    [STAThread] public static void Main(string[] args){
        var app=new Application();
        var shell=new Shell();
        if(args.Contains("--check")){
            shell.ShowInTaskbar=false;
            shell.Opacity=0;
            shell.Loaded+=async (_,_)=>{
                try{
                    await shell.Catalog();
                    if(shell.Page.Children.OfType<WrapPanel>().Last().Children.Count==0) throw new Exception("Нет карточек");
                    await shell.Details((await shell.api.Get("products"))[0]);
                    await shell.Auth(true);
                    app.Shutdown(0);
                }catch(Exception e){Console.Error.WriteLine(e);app.Shutdown(1);}
            };
        }
        app.Run(shell);
    }
    public Shell(){
        InitializeComponent();
        if(!Environment.GetCommandLineArgs().Contains("--check")) Loaded+=async (_,_)=>await Run(()=>Catalog());
    }
    async Task Run(Func<Task> action){
        IsEnabled=false;Note.Text="";
        try{await action();}
        catch(Exception ex){Note.Text=ex.Message;}
        finally{IsEnabled=true;}
    }
    static string S(JsonNode? n,string k)=>n?[k]?.ToString()??"";
    static long N(JsonNode? n,string k)=>long.TryParse(S(n,k),out var v)?v:0;
    static int Number(TextBox box)=>int.TryParse(box.Text,out var n)&&n>=0?n:throw new Exception("Введите неотрицательное целое число.");
    static T Add<T>(Panel p,T e) where T:UIElement{p.Children.Add(e);return e;}
    static TextBlock Txt(Panel p,string s,int size=15)=>Add(p,new TextBlock{Text=s,FontSize=size,FontWeight=size>16?FontWeights.SemiBold:FontWeights.Normal,Margin=new(5),TextWrapping=TextWrapping.Wrap,VerticalAlignment=VerticalAlignment.Center});
    static WrapPanel Row(Panel p)=>Add(p,new WrapPanel());
    static StackPanel Card(Panel p,double width=double.NaN){
        var box=new StackPanel();
        Add(p,new Border{Background=Brushes.White,Margin=new(5),Padding=new(12),CornerRadius=new(12),Child=box,Width=width});
        return box;
    }
    Button Btn(Panel p,string title,Func<Task> action,bool alt=false){
        var b=Add(p,new Button{Content=title});
        if(alt){b.Background=new SolidColorBrush(Color.FromRgb(228,237,230));b.Foreground=Brushes.DarkSlateGray;}
        b.Click+=async (_,_)=>await Run(action);return b;
    }
    static TextBox Field(Panel p,string label,string value="",int w=330){
        var col=Add(p,new StackPanel{Width=w,HorizontalAlignment=HorizontalAlignment.Left});
        Txt(col,label,13);return Add(col,new TextBox{Text=value});
    }
    static ComboBox Select(Panel p,IEnumerable<string> options,int index=0)=>Add(p,new ComboBox{ItemsSource=options.ToArray(),SelectedIndex=index,MaxWidth=480,HorizontalAlignment=HorizontalAlignment.Left});
    void Start(string title){
        Nav.Children.Clear();Page.Children.Clear();Scroll.ScrollToTop();
        Txt(Nav,"mellow     ",27);
        Btn(Nav,"Каталог",()=>Catalog());
        if(api.Login==null)Btn(Nav,"Войти / Создать аккаунт",()=>Auth(false),true);
        else{
            Btn(Nav,"Избранное",()=>Catalog(true),true);Btn(Nav,"Корзина",Cart,true);
            Btn(Nav,"Мои заказы",()=>History(),true);
            if(api.Admin){Btn(Nav,"Управление",Manage);Btn(Nav,"Все заказы",()=>History(true));}
            Btn(Nav,"Выйти · "+api.Login,async()=>{await api.Exit();await Catalog();},true);
        }
        Txt(Page,title,26);
    }
    Task Auth(bool create){
        Start(create?"Регистрация":"Вход");
        var p=Card(Page);
        var login=Field(p,"Логин · от 3 символов");
        Txt(p,"Пароль · от 8 символов");
        var pass=Add(p,new PasswordBox{Width=330,HorizontalAlignment=HorizontalAlignment.Left});
        var repeat=new PasswordBox{Width=330,HorizontalAlignment=HorizontalAlignment.Left};
        if(create){Txt(p,"Подтвердите пароль");Add(p,repeat);}
        var r=Row(p);
        Btn(r,create?"Создать аккаунт":"Войти",async()=>{
            if(create)await api.Send("register",new{login=login.Text,password=pass.Password,repeat=repeat.Password});
            await api.Enter(login.Text,pass.Password);await Catalog();
        });
        Btn(r,create?"Уже есть аккаунт":"Зарегистрироваться",()=>Auth(!create),true);
        return Task.CompletedTask;
    }
    static void Photo(Panel p,JsonNode x,int size){
        var path=Path.Combine(Images,Path.GetFileName(S(x,"image")));
        if(File.Exists(path))Add(p,new Image{Source=new BitmapImage(new Uri(path)),Width=size,Height=size});
        else Txt(p,"Нет фото");
    }
    static bool Available(JsonNode x)=>N(x,"active")==1&&N(x,"stock")>0;
    static string Price(JsonNode x)=>S(x,"price")+" ₽   ·   "+(Available(x)?"Осталось "+S(x,"stock"):"Недоступно");
    async Task Catalog(bool fav=false,string query="",int ci=0,string low="",string high=""){
        Start(fav?"Избранное":"Вещи на каждый день");
        var cats=await api.Get("categories");
        var bar=Row(Page);var q=Field(bar,"Название",query,230);
        var col=Add(bar,new StackPanel());Txt(col,"Категория",13);
        var cat=Select(col,cats.Select(x=>S(x,"name")).Prepend("Все категории"),ci);
        var min=Field(bar,"От, ₽",low,110);var max=Field(bar,"До, ₽",high,110);
        var buttons=Row(Page);
        Btn(buttons,"Найти",()=>Catalog(fav,q.Text,cat.SelectedIndex,min.Text,max.Text));
        Btn(buttons,"Сбросить",()=>Catalog(fav),true);
        var a=low==""?0:Number(min);var b=high==""?int.MaxValue:Number(max);
        if(a>b)throw new Exception("Нижняя цена больше верхней.");
        var data=await api.Get($"products?q={Uri.EscapeDataString(query)}&cat={(ci>0?N(cats[ci-1],"id"):0)}&min={a}&max={b}");
        if(fav){
            var ids=(await api.Get("me/favorites")).Select(x=>N(x,"pid")).ToHashSet();
            data=data.Where(x=>ids.Contains(N(x,"id"))).ToArray();
        }
        var grid=Row(Page);
        if(data.Length==0)Txt(grid,"Здесь пока нет товаров.");
        foreach(var x in data){
            var p=Card(grid,251);Photo(p,x,215);
            Txt(p,S(x,"label")+"   ·   ★ "+(x["rating"]==null?"нет оценок":S(x,"rating")),13);
            Txt(p,S(x,"name"),19);Txt(p,Price(x));
            var r=Row(p);Btn(r,"Открыть",()=>Details(x),true);
            var id=N(x,"id");
            if(api.Login!=null)Btn(r,"В корзину",async()=>{
                await api.Send($"me/cart/{id}?qty=1&add=true&move={fav}",null,"PUT");
                if(fav)await Catalog(true);Note.Text="Товар добавлен в корзину.";
            }).IsEnabled=Available(x);
            if(fav)Btn(p,"Удалить из избранного",async()=>{await api.Send($"me/favorites/{id}",null,"DELETE");await Catalog(true);},true);
        }
    }
    async Task Details(JsonNode x){
        Start(S(x,"name"));var id=N(x,"id");
        var row=Row(Page);Photo(row,x,246);var p=Card(row,460);
        Txt(p,Price(x),19);Txt(p,S(x,"description"));Txt(p,"В упаковке, шт. — "+S(x,"pack"));
        var r=Row(p);
        if(api.Login!=null){
            Btn(r,"Купить сейчас",()=>Confirm(id,N(x,"price"))).IsEnabled=Available(x);
            Btn(r,"В корзину",async()=>{await api.Send($"me/cart/{id}?qty=1&add=true",null,"PUT");await Cart();},true).IsEnabled=Available(x);
            Btn(r,"В избранное",async()=>{await api.Send($"me/favorites/{id}",null,"PUT");await Catalog(true);},true);
        }else Btn(r,"Войти для покупки",()=>Auth(false));
        if(api.Admin)Btn(p,"Изменить товар",()=>Edit(x));
        Txt(Page,"Отзывы",21);
        if(api.Login!=null){
            var line=Row(Page);var stars=Select(line,["5 ★","4 ★","3 ★","2 ★","1 ★"]);
            var body=Add(line,new TextBox{Width=390,MaxLength=1000});
            Btn(line,"Сохранить отзыв",async()=>{await api.Send($"me/reviews/{id}",new{stars=5-stars.SelectedIndex,body=body.Text});await Details(x);});
        }
        foreach(var review in await api.Get($"reviews/{id}")){
            var card=Card(Page);Txt(card,S(review,"login")+"    ★ "+S(review,"stars"),17);Txt(card,S(review,"body"));
            if(api.Admin)Btn(Row(card),"Удалить отзыв",async()=>{await api.Send("admin/reviews/"+S(review,"id"),null,"DELETE");await Details(x);},true);
        }
    }
}

