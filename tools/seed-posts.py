"""One-time mapping for the imported edition. Network updates never need the viewer."""
from pathlib import Path
import sqlite3,json,sys,re
p=Path(sys.argv[1])/'avdanyu-data'
def read(s):return sqlite3.connect(Path(s).resolve().as_uri()+'?mode=ro&immutable=1',uri=True)
idx=read(p/'avdanyu-index.db')
base=read(p/'avdanyu.db')
docs=read(sys.argv[2])
data={}
count=0
for ym,raw in base.execute('select month,data from months'):
    ids=dict(idx.execute('select ord,id from works where month=?',(ym,)))
    for j,w in enumerate(json.loads(raw)['works']):
        k=str(w.get('postId',''))
        if re.fullmatch(r'post-\d+',k) and j in ids:
            row=docs.execute('select doc from works where id=?',(ids[j],)).fetchone()
            if row and json.loads(row[0])['title']==w['title']:
                if k in data and data[k]!=ids[j]:data[k]=0
                else:data[k]=ids[j]
with open(sys.argv[3],'w',encoding='utf8') as f:
    for k,i in data.items():
        if i:f.write(f'{k}\t{i}\n');count+=1
print('mapped posts',count)
