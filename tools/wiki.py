"""Build a self-contained Wiki index alongside the existing 115 Local catalogue."""
import sys, sqlite3, json, re, unicodedata, collections, tempfile, base64
from pathlib import Path
from urllib.parse import unquote, parse_qs

home = Path(sys.argv[1]) / 'avdanyu-data'
data = Path(sys.argv[2]) if len(sys.argv)>2 else Path(__file__).resolve().parents[1]/'data'
def readonly(path):
    return sqlite3.connect(path.as_uri()+'?mode=ro&immutable=1',uri=True)
def norm(s):
    return unicodedata.normalize('NFKC',s).lower()
def key(s):
    s = re.sub('[^a-z0-9]', '', norm(s))
    s = re.sub(r'^\d+(?=[a-z])','',re.sub(r'^h\d+','',s))
    return re.sub(r'^([a-z]+)0*([0-9]+)v?$',r'\1\2',s)
def code(s):
    m=re.fullmatch(r'([a-z]+)(\d+)',key(s))
    return m[1].upper()+'-'+m[2].zfill(3) if m else s.upper()
def media(url):
    if len(url)>16384 or re.search(r'[\x00-\x1f\x7f]',url):return
    m=re.fullmatch(r'ed2k://\|file\|([^|]+)\|(\d{1,16})\|([0-9a-f]{32})\|(?:h=[a-z2-7]{32}\|)?/',url,re.I)
    if m and int(m[2])>0 and unquote(m[1]).strip().lower().endswith(('.mp4','.mkv','.avi','.wmv','.mov','.ts','.m4v')):
        return ('ed:'+m[3].upper(),int(m[2]))
    if url.lower().startswith('magnet:?'):
        q=parse_qs(url[8:])
        if len(q.get('xt',[]))!=1:return
        m=re.fullmatch('urn:btih:([0-9a-f]{40}|[a-z2-7]{32})',q['xt'][0],re.I)
        if m:
            h=m[1].upper()
            if len(h)==32:h=base64.b32decode(h).hex().upper()
            return 'bt:'+h,0

cat=readonly(data/'catalog.db')
idx=readonly(home/'avdanyu-index.db')
ids=collections.defaultdict(set)
tokens=collections.defaultdict(list)
for k,i in cat.execute('select k,id from codes'):
    ids[k].add(i)
    tokens[i].append(k)
months=dict(idx.execute('select id,month from works'))
if len(months)!=cat.execute('select count(*) from works').fetchone()[0]:
    raise ValueError('Catalogue and reference do not match')
aliases={n:json.loads(s) for n,s in cat.execute('select name,items from aliases')}
tmp=tempfile.NamedTemporaryFile(dir=data,suffix='.tmp',delete=False)
tmp.close()
db=sqlite3.connect(tmp.name)
db.executescript("""
pragma journal_mode=memory;
create table listing(id integer primary key,code text,published text,available integer,extra integer);
create table search(id integer primary key,words text);
create table supplement(id integer primary key, k text unique,doc text);
create table resources(rid integer primary key,id integer,source text,link text,bytes integer);
""")
extras={}
links=collections.defaultdict(dict)
owners=collections.defaultdict(set)
for filename,source in [('ltx_cache','LTX'),('ltx_community','LTX 社区')]:
    cache=json.loads((home/(filename+'.json')).read_text('utf-8-sig'))
    for r in cache['items']:
        k=key(r['code'])
        if not k:continue
        if len(ids[k])==1:i=next(iter(ids[k]))
        elif len(ids[k])>1:continue
        else:
            if k not in extras:
                i=1000000000+len(extras)
                actor=r.get('actress','')
                extras[k]=dict(mid=i,title=r['title'] or r['code'],zh=r.get('title_zh',''),date=r.get('date',''),
                    cover=r.get('cover',''),cast=r.get('actors') or ([actor] if actor else []),studio=r.get('maker',''),
                    director=r.get('director',''),tags=r.get('genres',[]),codes=[r['code']])
                tokens[i].append(k)
            i=extras[k]['mid']
        for u in r['links']:
            parsed=media(u)
            if not parsed:continue
            h,n=parsed
            owners[h].add(i)
            links[i].setdefault(h,(source,u,n))
available=set()
for i,resources in links.items():
    for h,(source,url,n) in resources.items():
        if len(owners[h])!=1:continue
        db.execute('insert into resources(id,source,link,bytes) values (?,?,?,?)',(i,source,url,n))
        available.add(i)

def add(i,m,extra):
    assert m['mid']==i
    cs=[s for s in m['codes'] if s]
    c=next((s.upper() for s in cs if re.fullmatch(r'[a-zA-Z0-9]+-\d{3,}',s)),code(cs[0]) if cs else '')
    dt=m['date'].replace('/','-').replace('.','-')
    if not re.match(r'^\d{4}-\d\d',dt):dt=months.get(i,'')
    words=[c,*tokens[i],*cs,*m['tags'],*m['cast'],*m.get('actors',[])]
    words.extend(m.get(f,'') for f in ('title','zh','studio','label','series','director'))
    for a in m['cast']:words.extend(aliases.get(a,[]))
    text=norm('|'.join(dict.fromkeys(str(s) for s in words if s)))
    db.execute('insert into listing values(?,?,?,?,?)',(i,c,dt,int(i in available),extra))
    db.execute('insert into search values(?,?)',(i,re.sub(r'[\s._-]+','',text)))
for i,doc in cat.execute('select id,doc from works'):
    if i not in months:raise ValueError('Invalid work id')
    add(i,json.loads(doc),0)
for k,m in extras.items():
    add(m['mid'],m,1)
    db.execute('insert into supplement values (?,?,?)',(m['mid'],k,json.dumps(m,ensure_ascii=False)))
db.executescript("""
create index recent on listing(published desc,id desc,available,extra);
create index by_code on listing(code,id,available,extra);
create index by_work on resources(id,bytes desc,rid);
pragma user_version=1;
""")
print('main/extra, count, with links:',db.execute('select extra,count(*),sum(available) from listing group by extra').fetchall())
print('links',db.execute('select count(*) from resources').fetchone()[0])
if db.execute('pragma quick_check').fetchone()!=('ok',):raise ValueError('index check')
db.close()
Path(tmp.name).replace(data/'wiki.db')
