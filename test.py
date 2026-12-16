"""Run after dotnet build -c Release. Only an isolated temporary database is used."""
import json, os, secrets, subprocess, tempfile, time, urllib.request, urllib.error
from pathlib import Path
from concurrent.futures import ThreadPoolExecutor
root=Path(__file__).resolve().parent
url='http://127.0.0.1:5287'
password=secrets.token_hex(12)
def call(path,body=None,token='',method=None,status=200):
    req=urllib.request.Request(url+'/'+path,None if body is None else json.dumps(body).encode(),
        {'Content-Type':'application/json','Authorization':'Bearer '+token},method=method)
    try: resp=urllib.request.urlopen(req,timeout=5)
    except urllib.error.HTTPError as e: resp=e
    data=resp.read()
    assert resp.code==status,(path,resp.code,status,data[:160])
    if status>=400:return
    return json.loads(data or b'{}')
def check():
    admin=call('login',dict(login='admin',password=password))['token']
    call('me/cart',status=401)
    call('register',dict(login='buyer',password=password,repeat='bad'),status=400)
    def register(name):
        x=dict(login=name,password=password,repeat=password)
        call('register',x)
        call('register',x,status=409)
        return call('login',x)['token']
    a,b=register('buyer'),register('another')
    call('admin/orders',token=a,status=403)
    assert len(call('products?cat=1&max=250'))==1
    assert len(call('products?q='+urllib.parse.quote('КРУЖ')))==1
    print('PASS guest, search, filters, registration, login and roles')
    call('me/favorites/1',None,a,'PUT')
    assert len(call('me/favorites',token=a))==1
    def cart(i,n=1,extra='',status=200):
        call(f'me/cart/{i}?qty={n}'+extra,None,a,'PUT',status)
    cart(1,1,'&move=true')
    assert not call('me/favorites',token=a)
    cart(2,2);cart(2);cart(1,999,status=400)
    def buy(i,total,point=1,status=200,token=a,address='Test'):
        return call('me/orders',dict(product=i,total=total,point=point,address=address),token,status=status)
    buy(1,400,0,400);buy(3,600,0,400);buy(4,890,0,400,address='')
    buy(4,890,0);assert len(call('me/cart',token=a))==2
    buy(0,600);assert not call('me/cart',token=a)
    assert not call('me/orders',token=b)
    orders=call('me/orders?oldest=true',token=a)
    assert orders[0]['total']==890 and len(orders[1]['items'])==2
    print('PASS favorites, cart, checkout, 400/600/890, ownership, date order')
    for t,s in [(a,5),(b,3)]:call('me/reviews/1',dict(stars=s,body='test'),t)
    assert call('products')[0]['rating']==4
    call('admin/reviews/'+str(call('reviews/1')[0]['id']),None,admin,'DELETE')
    assert call('products')[0]['rating']==5
    print('PASS reviews, average and moderation')
    cart(1);cart(2)
    p=call('products')[1]
    def edit(**kwargs):
        p.update(kwargs);call('admin/products',p,admin)
    edit(active=False);buy(0,600,status=400)
    assert call('products')[0]['stock']==19 and len(call('me/cart',token=a))==2
    edit(active=True,price=300,stock=1)
    assert call('me/orders',token=a)[0]['total']==600
    buy(0,600,status=400)
    def race(t):
        try:buy(2,300,token=t);return 1
        except AssertionError as e:
            assert e.args[0][1]==400
            return 0
    with ThreadPoolExecutor(2) as pool: assert sum(pool.map(race,[a,b]))==1
    assert call('products')[1]['stock']==0
    oid=call('admin/orders',token=admin)[0]['id']
    for code in (200,400):call('admin/orders/'+str(oid),dict(name='Отменён'),admin,'PUT',code)
    assert call('products')[1]['stock']==1
    print('PASS rollback, price snapshot, concurrent last unit and single refund')
with tempfile.TemporaryDirectory() as tmp:
    with open(Path(tmp)/'server.log','w') as log:
        proc=subprocess.Popen(['dotnet',str(root/'Api/bin/Release/net10.0/Api.dll'),'--urls',url],
             env=dict(os.environ,MARKET_ADMIN=password,MARKET_DB=str(Path(tmp)/'test.db')),stdout=log,stderr=log)
        try:
            for i in range(60):
                if proc.poll() is not None:raise RuntimeError((Path(tmp)/'server.log').read_text(errors='replace')[-1000:])
                try:urllib.request.urlopen(url);break
                except OSError:time.sleep(.1)
            check()
        finally:proc.terminate();proc.wait()

