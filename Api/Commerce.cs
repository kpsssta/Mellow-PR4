internal static class Commerce {
    static readonly string[] States=["Оформлен","В обработке","Передан в доставку","Готов к выдаче","Получен","Отменён"];
    public static void Map(WebApplication app){
        app.MapGet("/me/favorites",(HttpContext c)=>c.Db().Run("SELECT pid FROM favorites WHERE uid=?",c.UserId()));
        app.MapPut("/me/favorites/{id:int}",(HttpContext c,int id)=>{c.Db().Run("INSERT OR IGNORE INTO favorites VALUES(?,?)",c.UserId(),id);});
        app.MapDelete("/me/favorites/{id:int}",(HttpContext c,int id)=>{c.Db().Run("DELETE FROM favorites WHERE uid=? AND pid=?",c.UserId(),id);});
        app.MapGet("/me/cart",(HttpContext c)=>c.Db().Run("SELECT p.*,qty,qty*price subtotal FROM cart JOIN products p ON p.id=pid WHERE uid=?",c.UserId()));
        app.MapPut("/me/cart/{id:int}",(HttpContext c,int id,int qty,bool? add,bool? move)=>{
            var d=c.Db();var u=c.UserId();
            d.Atomic(()=>{
                Check(qty is >=0 and <=100000,"Некорректное количество.");
                if(add==true)qty=checked(qty+Convert.ToInt32(d.Run("SELECT qty FROM cart WHERE uid=? AND pid=?",u,id).FirstOrDefault()?["qty"]));
                if(qty==0){d.Run("DELETE FROM cart WHERE uid=? AND pid=?",u,id);return;}
                Check(d.Run("SELECT id FROM products WHERE id=? AND active=1 AND stock>=?",id,qty).Count>0,"Товар недоступен или недостаточно остатка.");
                d.Run("INSERT OR REPLACE INTO cart VALUES(?,?,?)",u,id,qty);
                if(move==true)d.Run("DELETE FROM favorites WHERE uid=? AND pid=?",u,id);
            });
        });
        app.MapPost("/me/orders",Checkout);
        app.MapGet("/me/orders",(HttpContext c,bool? oldest)=>Orders(c,false,oldest));
        app.MapGet("/admin/orders",(HttpContext c,bool? oldest)=>Orders(c,true,oldest));
        app.MapPut("/admin/orders/{id:int}",(HttpContext c,int id,Label x)=>{
            Check(States.Contains(x.Name),"Неизвестный статус.");
            var d=c.Db();
            d.Atomic(()=>{
                d.Run("UPDATE orders SET status=? WHERE id=? AND status NOT IN ('Получен','Отменён')",x.Name,id);
                Check(d.Changed==1,"Заказ уже закрыт или отсутствует.");
                if(x.Name=="Отменён")foreach(var l in d.Run("SELECT * FROM lines WHERE oid=?",id))
                    d.Run("UPDATE products SET stock=stock+? WHERE id=?",l["qty"]!,l["pid"]!);
            });
        });
        app.MapDelete("/admin/reviews/{id:int}",(HttpContext c,int id)=>{c.Db().Run("DELETE FROM reviews WHERE id=?",id);});
        app.MapGet("/admin/points",(HttpContext c)=>c.Db().Run("SELECT * FROM points"));
        foreach(var table in new[]{"points","categories"}){
            app.MapPost("/admin/"+table,(HttpContext c,Label x)=>{
                Check(!string.IsNullOrWhiteSpace(x.Name),"Заполните название или адрес.");
                var d=c.Db();
                if(x.Id==0)d.Run($"INSERT INTO {table}(name) VALUES(?)",x.Name.Trim());
                else d.Run($"UPDATE {table} SET name=? WHERE id=?",x.Name.Trim(),x.Id);
                Check(d.Changed==1,"Запись не найдена.");
                if(table=="points")d.Run("UPDATE points SET active=? WHERE id=?",x.Active?1:0,x.Id==0?d.Id:x.Id);
            });
        }
        app.MapPost("/admin/products",(HttpContext c,Product x)=>{
            Check(!string.IsNullOrWhiteSpace(x.Name)&&!string.IsNullOrWhiteSpace(x.Description)&&x.Price is >0 and <=10000000 && x.Stock is >=0 and <=100000 && x.Pack>0 &&
                System.Text.RegularExpressions.Regex.IsMatch(x.Image??"",@"^[\w -]+\.(jpg|jpeg|png)$",System.Text.RegularExpressions.RegexOptions.IgnoreCase),"Проверьте поля товара, цену, фото и остаток.");
            var d=c.Db();
            object[] a=[x.Name.Trim(),x.Description,x.Price,x.Stock,x.Pack,x.Category,x.Image!,x.Active?1:0];
            if(x.Id==0)d.Run("INSERT INTO products(name,description,price,stock,pack,category,image,active) VALUES(?,?,?,?,?,?,?,?)",a);
            else d.Run("UPDATE products SET name=?,description=?,price=?,stock=?,pack=?,category=?,image=?,active=? WHERE id=?",[..a,x.Id]);
            Check(d.Changed==1,"Нет товара.");
        });
    }
    static object Orders(HttpContext c,bool all,bool? oldest){
        var d=c.Db();
        var sort=oldest==true?"ASC":"DESC";
        var list=d.Run($"SELECT o.*,u.login FROM orders o JOIN users u ON u.id=o.uid WHERE ?='1' OR uid=? ORDER BY created {sort},o.id {sort}",all?1:0,c.UserId());
        foreach(var row in list)row["items"]=d.Run("SELECT * FROM lines WHERE oid=?",row["id"]!);
        return list;
    }
    static object Checkout(HttpContext c,Purchase x){
        var d=c.Db();var u=c.UserId();long id=0,total=0;
        d.Atomic(()=>{
            var rows=x.Product==0
                ?d.Run("SELECT p.*,qty FROM cart JOIN products p ON p.id=pid WHERE uid=?",u)
                :d.Run("SELECT *,1 qty FROM products WHERE id=?",x.Product);
            Check(rows.Count>0,"Корзина пуста или товар не найден.");
            total=rows.Sum(r=>(long)r["qty"]!*(long)r["price"]!);
            Check(total==x.Total,"Цена или корзина изменились. Обновите каталог.");
            var address=x.Address?.Trim();
            if(x.Point==0)Check(total>600 && !string.IsNullOrWhiteSpace(address),"Для доставки нужны адрес и сумма больше 600 ₽.");
            else{
                address=d.Run("SELECT name FROM points WHERE id=? AND active=1",x.Point).FirstOrDefault()?["name"] as string;
                Check(address!=null,"Выберите действующий ПВЗ.");
            }
            d.Run("INSERT INTO orders(uid,point,destination,total) VALUES(?,NULLIF(?,'0'),?,?)",u,x.Point,address!,total);
            id=d.Id;
            foreach(var r in rows){
                d.Run("UPDATE products SET stock=stock-? WHERE id=? AND stock>=? AND active=1",r["qty"]!,r["id"]!,r["qty"]!);
                Check(d.Changed==1,"Недостаточно товара или продажи приостановлены.");
                d.Run("INSERT INTO lines VALUES(?,?,?,?,?)",id,r["id"]!,r["name"]!,r["price"]!,r["qty"]!);
            }
            if(x.Product==0)d.Run("DELETE FROM cart WHERE uid=?",u);
        });
        return new {id,total};
    }
}
record Purchase(int Product,int Point,string? Address,long Total);
record Label(string Name,int Id=0,bool Active=true);
record Product(string Name,string Description,int Category,string Image,int Price,int Stock,int Pack,bool Active,int Id=0);

