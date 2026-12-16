using System.Collections.Concurrent;
using System.Security.Cryptography;

var app = WebApplication.CreateBuilder(args).Build();
var file = Environment.GetEnvironmentVariable("MARKET_DB") ?? Path.Combine(AppContext.BaseDirectory,"market.db");
var tokens = new ConcurrentDictionary<string,Session>();
static byte[] Hash(string pass,string salt) =>
    Rfc2898DeriveBytes.Pbkdf2(pass,Convert.FromHexString(salt),120000,HashAlgorithmName.SHA256,32);
static void AddUser(Db d,string login,string pass,int admin){
    var salt=Convert.ToHexString(RandomNumberGenerator.GetBytes(16));
    d.Run("INSERT INTO users(login,salt,hash,admin) VALUES(?,?,?,?)", login,salt,Convert.ToHexString(Hash(pass,salt)),admin);
}
using(var d=new Db(file)){
    d.Atomic(()=>{
        foreach(var s in File.ReadAllText(Path.Combine(AppContext.BaseDirectory,"schema.sql")).Split(';'))
            if(!string.IsNullOrWhiteSpace(s)) d.Run(s);
        if(d.Run("SELECT id FROM users WHERE admin=1").Count==0){
            var password=Environment.GetEnvironmentVariable("MARKET_ADMIN");
            if(password is not {Length:>=8}) throw new Exception("Задайте MARKET_ADMIN от 8 символов.");
            AddUser(d,"admin",password,1);
        }
    });
}
app.Use(async (ctx,next)=>{
    var token=ctx.Request.Headers.Authorization.ToString();
    tokens.TryGetValue(token,out var session);
    if(session?.Until<DateTime.UtcNow){ tokens.TryRemove(token,out _); session=null; }
    var path=ctx.Request.Path;
    if(path.StartsWithSegments("/me") || path.StartsWithSegments("/admin")){
        if(session==null){ctx.Response.StatusCode=401;return;}
        if(path.StartsWithSegments("/admin") && !session.Admin){ctx.Response.StatusCode=403;return;}
    }
    using var d=new Db(file);
    ctx.Items["id"]=session?.Id??0L;
    ctx.Items["db"]=d;
    try{await next();}
    catch(ArgumentException e){ctx.Response.StatusCode=400; await ctx.Response.WriteAsync(e.Message);}
    catch(InvalidOperationException){ctx.Response.StatusCode=409; await ctx.Response.WriteAsync("Проверьте уникальность и связи данных.");}
});
app.MapGet("/",()=> "Mellow");
app.MapPost("/register",(HttpContext c,Account x)=>{
    Check(x.Login?.Trim().Length>=3 && x.Password?.Length>=8 && x.Password==x.Repeat,"Нужны логин от 3 символов и два одинаковых пароля от 8 символов.");
    AddUser(c.Db(),x.Login!.Trim().ToLowerInvariant(),x.Password!,0);
});
app.MapPost("/login",(HttpContext c,Account x)=>{
    var r=c.Db().Run("SELECT * FROM users WHERE login=?",(x.Login??"").Trim().ToLowerInvariant()).SingleOrDefault();
    Check(r!=null && CryptographicOperations.FixedTimeEquals(Hash(x.Password??"",(string)r["salt"]!),Convert.FromHexString((string)r["hash"]!)),"Неверный логин или пароль.");
    string token=Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
    bool admin=(long)r!["admin"]! == 1;
    tokens["Bearer "+token]=new((long)r["id"]!,admin,DateTime.UtcNow.AddHours(2));
    return new {token,admin};
});
app.MapPost("/me/logout",(HttpContext c)=>{tokens.TryRemove(c.Request.Headers.Authorization.ToString(),out _);});
app.MapGet("/categories",(HttpContext c)=>c.Db().Run("SELECT * FROM categories"));
app.MapGet("/points",(HttpContext c)=>c.Db().Run("SELECT * FROM points WHERE active=1"));
app.MapGet("/products",(HttpContext c,string? q,int? cat,int? min,int? max)=>
    c.Db().Run("""
    SELECT p.*,c.name label,(SELECT round(avg(stars),1) FROM reviews WHERE pid=p.id) rating
    FROM products p JOIN categories c ON c.id=p.category
    WHERE (?='0' OR category=?) AND price BETWEEN ? AND ? ORDER BY p.id
    """,cat??0,cat??0,min??0,max??int.MaxValue)
    .Where(r=>r["name"]!.ToString()!.Contains(q??"",StringComparison.OrdinalIgnoreCase)).ToArray());
app.MapGet("/reviews/{id:int}",(HttpContext c,int id)=>c.Db().Run("SELECT r.id,u.login,r.body,r.stars FROM reviews r JOIN users u ON u.id=r.uid WHERE pid=? ORDER BY r.id DESC",id));
app.MapPost("/me/reviews/{id:int}",(HttpContext c,int id,Review x)=>{
    Check(x.Stars is >=1 and <=5 && x.Body?.Trim().Length is >0 and <=1000,"Введите отзыв до 1000 знаков и оценку 1–5.");
    c.Db().Run("INSERT OR REPLACE INTO reviews(uid,pid,body,stars) VALUES(?,?,?,?)",c.UserId(),id,x.Body!.Trim(),x.Stars);
});
Commerce.Map(app);
app.Run();

record Account(string Login,string Password,string? Repeat);
record Review(int Stars,string Body);
record Session(long Id,bool Admin,DateTime Until);
static class Context {
    public static Db Db(this HttpContext c)=>(Db)c.Items["db"]!;
    public static long UserId(this HttpContext c)=>(long)c.Items["id"]!;
    public static void Check(bool valid,string message){if(!valid)throw new ArgumentException(message);}
}
