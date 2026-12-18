"""Prepare independent live catalogue files from the 1.3 snapshots. Never overwrite a live database."""
from pathlib import Path
import sys,sqlite3,json,shutil
root=Path(sys.argv[1])
out=root/'wiki14'
out.mkdir(exist_ok=False)
for f in ['catalog.db','wiki.db']:shutil.copyfile(root/f,out/f)
db=sqlite3.connect(out/'wiki.db')
db.execute('attach database ? as ref',(str(out/'catalog.db'),))
db.executescript('''
create table posts(post text primary key, id integer);
create table pending(id integer primary key, attempts integer default 0);
create table facets(kind text, value text, id integer);
create table syncState(k text primary key,v text);
create table customTitle(id integer primary key, v text);
create table retired(identity text primary key);
create table aliasesMap(id integer primary key,target integer);
''')
with open(sys.argv[2],encoding='utf8') as f:
 db.executemany('insert or ignore into posts values(?,?)',(s.strip().split('\t') for s in f))
for i,doc in db.execute('select id,doc from ref.works union all select id,doc from supplement'):
 m=json.loads(doc)
 if not m.get('zh') and m.get('title') and m['title'] not in m.get('codes',[]):db.execute('insert into pending(id) values(?)',(i,))
 rows=[]
 for k in ('cast','actors','director','studio','series','label'):
  v=m.get(k)
  for n in (v if isinstance(v,list) else [v]):
   if n:rows.append((k,n,i))
 db.executemany('insert into facets values(?,?,?)',rows)
db.executescript('''
create index findFacet on facets(kind,value,id);
create index workFacet on facets(id);
create index refcode on supplement(k);
pragma user_version=2;
''')
print('ids,facets,to translate',*[db.execute('select count(*) from '+t).fetchone()[0] for t in ('posts','facets','pending')])
for schema in ('main','ref'):assert db.execute('pragma '+schema+'.quick_check').fetchone()==('ok',)
db.close()
