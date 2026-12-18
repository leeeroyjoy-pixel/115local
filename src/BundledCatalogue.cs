using System.IO;
using System.Text.Json;

namespace Local115;

partial class LiveStore
{
    const string Edition = "20261218";
    public bool HasBundle => State("bundle") == Edition;
    void MarkBundle()
    {
        Put("bundle", Edition);
        if (State("archiveMode") != "done") Put("archiveMode", "bundled");
        Put("archiveError", "");
    }

    public void VerifyBundle()
    {
        if (Num("select count(*) from ref.works") != 119928 ||
            Num("select count(*) from listing") != 121118 ||
            Num("select count(*) from supplement") != 1190 ||
            Num("select count(*) from ref.codes") != 120063 ||
            Num("select count(*) from resources") != 0 ||
            Num("select count(*) from syncState") != 0 ||
            Num("select count(*) from customTitle") != 0 ||
            Num("select count(*) from listing l join search s on s.id=l.id left join ref.works w on w.id=l.id left join supplement x on x.id=l.id where (l.extra=0 and w.id is not null) or (l.extra=1 and x.id is not null)") != 121118 ||
            Get("pragma main.quick_check") != "ok" || Get("pragma ref.quick_check") != "ok")
            throw new InvalidDataException("Invalid reference catalogue");
        MarkBundle();
    }

    // Old installs allocated IDs independently. Never assume the same number means the same work.
    public void MergeBundle(string folder)
    {
        Exec("attach database $p0 as baseCat", Path.Combine(folder, "catalog.db"));
        Exec("attach database $p0 as baseWiki", Path.Combine(folder, "wiki.db"));
        db.CreateFunction<string, long, string?, string>("change_id", (doc, id, title) =>
        {
            if (title != null)
            {
                var meta = JsonSerializer.Deserialize<Meta>(doc)!;
                meta.mid = checked((int)id);
                meta.zh = title;
                return JsonSerializer.Serialize(meta);
            }
            // Frozen base records start with the numeric mid field. Preserve every other field.
            if (!doc.StartsWith("{\"mid\":", StringComparison.Ordinal)) throw new InvalidDataException();
            return "{\"mid\":" + id + doc[doc.IndexOf(',')..];
        });
        Atomic(() =>
        {
            // An older offline edition can already contain this complete reference set.
            if (Num("""
                select count(*) from baseWiki.listing b join main.listing l on b.id=l.id
                where b.code is l.code and b.extra=l.extra
                """) == 121118)
            {
                MarkBundle();
                return 0;
            }
            // A matching post is authoritative. Fall back only to unambiguous codes.
            Exec("""
                create temp table mapping(src integer primary key, dest integer unique, fresh integer default 0);
                insert or ignore into mapping(src,dest)
                    select b.id,min(p.id) from baseWiki.posts b join main.posts p on p.post=b.post
                    group by b.id having count(distinct p.id)=1;
                insert or ignore into mapping(src,dest)
                    select b.id,l.id from baseWiki.listing b join main.listing l on b.id=l.id
                    where b.code=l.code and b.code<>'' and b.extra=l.extra;
                create temp table known(k text primary key, id integer);
                insert into known select k,min(id) from ref.codes group by k having count(*)=1;
                insert or ignore into known select k,id from main.supplement;
                insert or ignore into mapping(src,dest)
                    select b.id,min(k.id) from
                      (select k,min(id) id from baseCat.codes group by k having count(*)=1
                       union all select k,id from baseWiki.supplement) b
                    join known k on k.k=b.k group by b.id having count(distinct k.id)=1;
                """);
            int low = Num("select max(id) from listing where id<1000000000");
            int high = Math.Max(1000000000, Num("select max(id) from listing") + 1);
            Exec("""
                insert into mapping select id,case when id<1000000000 then $p0+id else $p1+(id-1000000000) end,1
                    from baseWiki.listing where id not in (select src from mapping);
                create temp table incoming(src integer primary key, dest integer unique);
                insert into incoming select m.src,m.dest from mapping m join baseWiki.listing b on b.id=m.src
                    where m.fresh=1 or (b.extra=0 and m.dest in (select id from main.supplement));
                """, low, high);
            // Promote existing LTX placeholders in place. Links, local titles and marks keep their IDs.
            Exec("""
                insert or ignore into ref.aliases select * from baseCat.aliases;
                insert or ignore into ref.avatars select * from baseCat.avatars;
                delete from main.supplement where id in (select dest from incoming);
                insert into ref.works select i.dest,change_id(w.doc,i.dest,t.v)
                    from incoming i join baseCat.works w on i.src=w.id left join main.customTitle t on t.id=i.dest;
                insert or ignore into ref.codes select c.k,m.dest from baseCat.codes c join mapping m on c.id=m.src;
                insert into main.supplement select i.dest,s.k,change_id(s.doc,i.dest,null)
                    from incoming i join baseWiki.supplement s on s.id=i.src;
                insert or replace into main.listing select i.dest,l.code,l.published,
                    exists(select 1 from main.resources r where r.id=i.dest),l.extra
                    from incoming i join baseWiki.listing l on l.id=i.src;
                insert or replace into main.search select i.dest,s.words
                    from incoming i join baseWiki.search s on s.id=i.src;
                delete from main.facets where id in (select dest from incoming);
                insert into main.facets select f.kind,f.value,i.dest
                    from baseWiki.facets f join incoming i on i.src=f.id;
                insert or ignore into main.posts select p.post,m.dest from baseWiki.posts p join mapping m on m.src=p.id;
                delete from main.pending where id in (select dest from incoming);
                insert or ignore into main.pending select i.dest,0 from incoming i join baseWiki.pending p on p.id=i.src
                    where i.dest not in (select id from main.customTitle);
                """);
            // Backfill missing translations without losing a user edit or newer metadata.
            using var titles = Q("""
                select m.dest,b.doc from mapping m join baseCat.works b on b.id=m.src
                  join main.pending p on p.id=m.dest where m.fresh=0
                  and m.dest not in (select id from main.customTitle)
                """);
            var fill = new List<(int id, string text)>();
            using (var reader = titles.ExecuteReader())
                while (reader.Read())
                {
                    var text = JsonSerializer.Deserialize<Meta>(reader.GetString(1))!.zh;
                    if (text.Length > 0) fill.Add((reader.GetInt32(0), text));
                }
            foreach (var item in fill) Title(item.id, item.text, false);
            Exec("""
                update main.search set words=words||'|'||lower((select v from main.customTitle t where t.id=search.id))
                    where id in (select id from main.customTitle) and id in (select dest from incoming);
                """);
            if (Num("select count(*) from mapping m join main.listing l on l.id=m.dest join main.search s on s.id=m.dest") != 121118 ||
                Num("select count(*) from mapping m join baseCat.works b on m.src=b.id join ref.works w on w.id=m.dest") != 119928)
                throw new InvalidDataException("Incomplete upgrade");
            MarkBundle();
            return 0;
        });
    }
}
