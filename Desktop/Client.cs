using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Nodes;

namespace Mellow;
sealed class Client {
    readonly HttpClient http=new(){BaseAddress=new Uri("http://127.0.0.1:5184/"),Timeout=TimeSpan.FromSeconds(10)};
    public bool Admin {get;private set;}
    public string? Login {get;private set;}
    public async Task<JsonNode> Send(string path,object? body=null,string method="POST"){
        using var request=new HttpRequestMessage(new HttpMethod(method),path);
        if(body!=null)request.Content=JsonContent.Create(body);
        using var result=await http.SendAsync(request);
        var text=await result.Content.ReadAsStringAsync();
        if(!result.IsSuccessStatusCode)throw new Exception(text.Length is >0 and <200?text:"Проверьте данные или войдите заново.");
        return JsonNode.Parse(text==""?"{}":text)!;
    }
    public async Task<JsonNode[]> Get(string path)=>(await Send(path,null,"GET")).AsArray().OfType<JsonNode>().ToArray();
    public async Task Enter(string login,string password){
        var r=await Send("login",new{login,password});
        http.DefaultRequestHeaders.Authorization=new("Bearer",r["token"]!.ToString());
        Admin=(bool)r["admin"]!; Login=login;
    }
    public async Task Exit(){
        try{await Send("me/logout");}catch{}
        http.DefaultRequestHeaders.Authorization=null;Admin=false;Login=null;
    }
}
