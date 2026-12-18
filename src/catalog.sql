create table works(id integer primary key, doc text not null);
create table codes(k text, id integer, unique(k,id));
create index ci on codes(id);
create table avatars(name text primary key, data blob);
create table aliases(name text primary key, items text);
