"""One-time offline import into an independent, read-only catalogue and first local snapshot."""
import sys,sqlite3,json,re,os,ast,collections
from pathlib import Path
root=Path(__file__).resolve().parents[1]
ref=Path(sys.argv[1])
src=ref/'avdanyu-data'
folder=root/'data'
folder.mkdir(exist_ok=True)
def db(n):
 return sqlite3.connect((src/n).as_uri()+'?mode=ro&immutable=1',uri=True)
def load(p):return json.loads(p.read_text(encoding='utf-8-sig'))
def pack(o):return json.dumps(o,ensure_ascii=False,separators=(',',':'))
def export(name,value):
 (folder/name).write_text(pack(value),encoding='utf8')
if not (folder/'catalog.db').exists():
 out=sqlite3.connect(folder/'catalog.new')
 out.executescript('''pragma journal_mode=memory;
 create table works(id integer primary key, doc text not null);
 create table codes(k text, id integer, unique(k,id));
 create table avatars(name text primary key, data blob);
 create table aliases(name text primary key, items text);
 ''')
 trans=load(src/'translations.json')
 aliases=load(src/'actor_aliases.json')
 out.executemany('insert into aliases values(?,?)',((k,pack(v)) for k,v in aliases.items()))
 out.executemany('insert into avatars select ?,?',db('avatars.db').execute('select name,data from avatars'))
 idx=db('avdanyu-index.db')
 out.execute('create temp table import_map (id integer primary key,ms text,pos integer)')
 out.executemany('insert into import_map values(?,?,?)',idx.execute('select id,month,ord from works'))
 out.execute('create index mm on import_map(ms,pos)')
 out.executemany('insert or ignore into codes values(?,?)',idx.execute("select code_key,work_id from work_codes where code_key<>''"))
 out.execute('create index ci on codes(id)')
 for ms,raw in db('avdanyu.db').execute('select month,data from months order by month'):
  rows=json.loads(raw)['works']
  ids=dict(out.execute('select pos,id from import_map where ms=?',(ms,)))
  assert len(ids)==len(rows)
  people=collections.defaultdict(lambda:collections.defaultdict(list))
  for i,role,n in idx.execute('select work_id,role,name from work_people p join works w on w.id=p.work_id where w.month=?',(ms,)):
   if n and n not in people[i][role]:people[i][role].append(n)
  batch=[]
  for pos,w in enumerate(rows):
   i=ids[pos]
   text=lambda field:(w.get(field) or {}).get('text','') if isinstance(w.get(field),dict) else w.get(field) or ''
   genres=[z.get('name','') if isinstance(z,dict) else str(z) for z in w.get('genres') or []]
   codes=[str(text(z)).split('\n')[0].strip() for z in ['deliveryCode','makerCode','code','widgetCode']]
   obj=dict(mid=i,title=text('title'),zh=trans.get(text('title'),''),date=text('releaseDate') or text('deliveryDate') or text('date'),duration=text('duration'),cover=text('cover'),cast=people[i]['actress'],actors=people[i]['actor'],studio=text('maker'),director=text('director'),series=text('series'),label=text('label'),tags=genres,codes=codes)
   batch.append((i,pack(obj)))
  out.executemany('insert into works values (?,?)',batch)
 out.commit()
 print('catalog',out.execute('select count(*) from works').fetchone()[0],out.execute('select count(*) from avatars').fetchone()[0],flush=True)
 assert out.execute('pragma quick_check').fetchone()==('ok',)
 out.close()
 (folder/'catalog.new').replace(folder/'catalog.db')
# Extract only the static publisher lookup, never execute reference project code.
tree=ast.parse((ref/'scripts/crawler_service.py').read_text(encoding='utf-8-sig'))
for node in tree.body:
 if isinstance(node,ast.Assign) and getattr(node.targets[0],'id','')=='MGS_MAKER_SLUG':
  export('makers.json',ast.literal_eval(node.value))
if len(sys.argv)>3 and not (folder/'library.db').exists():
 videos=load(Path(sys.argv[2]))
 paths=load(Path(sys.argv[3]))
 assert len(videos)==len({x['id'] for x in videos})
 for item in videos:
  item['path']=paths[item['parent_id']]
  item['added']=int(item['id'])
 export('seed.json',videos)
 print('seed',len(videos))
