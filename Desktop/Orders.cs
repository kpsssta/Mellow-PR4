using System.IO;
using System.Text.Json.Nodes;
using System.Windows;
using System.Windows.Controls;
namespace Mellow;
public partial class Shell{
    async Task Cart(){
        Start("Корзина");
        var rows=await api.Get("me/cart");
        if(rows.Length==0){Txt(Page,"Корзина пуста.");return;}
        foreach(var x in rows){
            var r=Row(Card(Page));Photo(r,x,72);
            Txt(r,$"{S(x,"name")}   ·   {S(x,"price")} ₽ × {S(x,"qty")} = {S(x,"subtotal")} ₽",17);
            async Task Set(long qty){
                await api.Send($"me/cart/{N(x,"id")}?qty={qty}",null,"PUT");await Cart();
            }
            Btn(r,"−",()=>Set(N(x,"qty")-1),true).IsEnabled=N(x,"qty")>1;
            Btn(r,"+",()=>Set(N(x,"qty")+1),true);
            Btn(r,"Удалить",()=>Set(0),true);
            if(!Available(x)||N(x,"stock")<N(x,"qty"))Txt(r,"Недостаточно товара");
        }
        var total=rows.Sum(x=>N(x,"subtotal"));
        Btn(Row(Page),$"Оформить всё  ·  {total} ₽",()=>Confirm(0,total));
    }
    async Task Confirm(long product,long total){
        Start($"Получение заказа  ·  {total} ₽");
        var p=Card(Page);var points=await api.Get("points");
        Txt(p,"Пункт выдачи",18);
        var point=Select(p,points.Select(x=>S(x,"name")));
        Btn(Row(p),"Заказать с самовывозом",()=>Submit(N(points[point.SelectedIndex],"id"),"")).IsEnabled=points.Length>0;
        if(total>600){
            var address=Field(p,"Адрес доставки",w:480);
            Btn(Row(p),"Заказать доставку",()=>Submit(0,address.Text));
        }else Txt(p,"Доставка доступна при сумме больше 600 ₽.");
        async Task Submit(long point,string address){
            var order=await api.Send("me/orders",new{product,total,point,address});
            await History();Note.Text="Заказ №"+S(order,"id")+" оформлен.";
        }
    }
    async Task History(bool all=false,bool old=false){
        Start(all?"Заказы покупателей":"Мои заказы");
        Btn(Row(Page),old?"Показать сначала новые":"Показать сначала старые",()=>History(all,!old),true);
        var rows=await api.Get((all?"admin":"me")+"/orders?oldest="+old);
        if(rows.Length==0)Txt(Page,"Заказов пока нет.");
        foreach(var x in rows){
            var p=Card(Page);
            Txt(p,$"№ {S(x,"id")}    ·    {S(x,"status")}    ·    {S(x,"total")} ₽",19);
            Txt(p,S(x,"created")+" UTC   ·   "+S(x,"login")+"   ·   "+(x["point"]==null?"Доставка":"ПВЗ")+" — "+S(x,"destination"));
            var details=new StackPanel();
            Add(p,new Expander{Header="Состав заказа",Content=details});
            foreach(var l in x["items"]!.AsArray())
                Txt(details,$"{S(l,"title")}   ·   {S(l,"qty")} × {S(l,"price")} ₽ = {N(l,"price")*N(l,"qty")} ₽");
            if(all && S(x,"status") is not ("Отменён" or "Получен")){
                string[] states=["Оформлен","В обработке","Передан в доставку","Готов к выдаче","Получен","Отменён"];
                var r=Row(p);var st=Select(r,states,Array.IndexOf(states,S(x,"status")));
                Btn(r,"Изменить статус",async()=>{await api.Send("admin/orders/"+S(x,"id"),new{name=st.SelectedItem},"PUT");await History(all,old);});
            }
        }
    }
    async Task Manage(){
        Start("Управление магазином");
        Btn(Row(Page),"Новый товар",()=>Edit(null));
        Txt(Page,"Для изменения товара или удаления отзыва откройте карточку товара в каталоге.");
        foreach(var path in new[]{"categories","points"}){
            var points=path=="points";Txt(Page,points?"Пункты выдачи":"Категории",19);
            var data=await api.Get(points?"admin/points":path);
            foreach(var item in data.Cast<JsonNode?>().Prepend(null)){
                var line=Row(Page);var name=Add(line,new TextBox{Text=S(item,"name"),Width=340});
                var on=new CheckBox{Content="Открыт",IsChecked=item==null||N(item,"active")==1,VerticalAlignment=VerticalAlignment.Center};
                if(points)Add(line,on);
                Btn(line,item==null?"Добавить":"Сохранить",async()=>{
                    await api.Send("admin/"+path,new{id=N(item,"id"),name=name.Text,active=on.IsChecked==true});await Manage();
                },item!=null);
            }
        }
    }
    async Task Edit(JsonNode? x){
        Start(x==null?"Новый товар":"Изменение товара");
        var p=Card(Page);var cats=await api.Get("categories");
        var name=Field(p,"Товар",S(x,"name"));var desc=Field(p,"Описание",S(x,"description"),540);
        var r=Row(p);var price=Field(r,"Цена, ₽",S(x,"price"),150);var stock=Field(r,"Остаток",S(x,"stock"),150);var pack=Field(r,"Штук в упаковке",x==null?"1":S(x,"pack"),170);
        Txt(p,"Категория");
        var cat=Select(p,cats.Select(y=>S(y,"name")),Math.Max(0,Array.FindIndex(cats,y=>N(y,"id")==N(x,"category"))));
        var active=Add(p,new CheckBox{Content="Доступен для покупки",IsChecked=x==null||N(x,"active")==1,Margin=new(6)});
        var image=Field(p,"Имя файла в Images",x==null?"book.jpg":S(x,"image"),480);
        Btn(Row(p),"Выбрать фотографию",()=>{
            var dlg=new Microsoft.Win32.OpenFileDialog{Filter="Фото|*.png;*.jpg;*.jpeg"};
            if(dlg.ShowDialog()==true){
                var file=Guid.NewGuid().ToString("N")+Path.GetExtension(dlg.FileName);
                File.Copy(dlg.FileName,Path.Combine(Images,file));image.Text=file;
            }
            return Task.CompletedTask;
        },true);
        Btn(Row(p),"Сохранить товар",async()=>{
            if(Path.GetFileName(image.Text)!=image.Text||!File.Exists(Path.Combine(Images,image.Text)))throw new Exception("Выберите изображение.");
            await api.Send("admin/products",new{id=N(x,"id"),name=name.Text,description=desc.Text,category=N(cats[cat.SelectedIndex],"id"),price=Number(price),stock=Number(stock),pack=Number(pack),image=image.Text,active=active.IsChecked==true});
            await Catalog();
        });
    }
}
