// PasswordChanger1C-big — смена пароля пользователя 1С, БЕЗ ограничения 2 ГБ.
// Файловые базы 8.3.x (проверено) и 8.2.14 (порт оригинала), клиент-сервер MS SQL и PostgreSQL.
// Основа: PasswordChanger1C (alex-bochkov, GPL-3.0, github.com/alex-bochkov/PasswordChanger1C). Лицензия GPL-3.0.
// Функция ПОДБОРА (перебора) паролей намеренно удалена: инструмент только задаёт новый пароль. Сборка — build.cmd рядом.
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using System.Data;
using System.Data.SqlClient;
using System.Drawing;
using System.Windows.Forms;

static class Util {
    public static ushort U16(byte[] b,int o){ return BitConverter.ToUInt16(b,o); }
    public static int    U32(byte[] b,int o){ return BitConverter.ToInt32(b,o); }
    public static long   I64(byte[] b,int o){ return BitConverter.ToInt64(b,o); }
    public static byte[] ReadAt(FileStream f,long off,int n){ f.Seek(off,SeekOrigin.Begin); var b=new byte[n]; int r=0; while(r<n){int k=f.Read(b,r,n-r); if(k<=0)break; r+=k;} return b; }

    public static List<string> ParseTop(string text){
        if(text.Length>0 && text[0]=='﻿') text=text.Substring(1);
        string s=text.Trim();
        if(!(s.StartsWith("{")&&s.EndsWith("}"))) throw new Exception("не структура 1С");
        s=s.Substring(1,s.Length-2);
        var tokens=new List<string>(); int depth=0; bool inq=false; var cur=new StringBuilder();
        for(int i=0;i<s.Length;i++){ char c=s[i];
            if(inq){ if(c=='"'){ if(i+1<s.Length&&s[i+1]=='"'){cur.Append('"'); i++; continue;} inq=false; cur.Append(c);} else cur.Append(c); }
            else { if(c=='"'){inq=true; cur.Append(c);} else if(c=='{'){depth++; cur.Append(c);} else if(c=='}'){depth--; cur.Append(c);}
                   else if(c==','&&depth==0){ tokens.Add(cur.ToString()); cur.Clear(); } else cur.Append(c); } }
        tokens.Add(cur.ToString()); return tokens;
    }
    public static string Unquote(string t){ t=t.Trim(); if(t.Length>=2&&t[0]=='"'&&t[t.Length-1]=='"') return t.Substring(1,t.Length-2).Replace("\"\"","\""); return t; }

    public static byte[] Decode(byte[] enc, out int kbase, out byte[] key){
        kbase=enc[0]; key=new byte[kbase]; Array.Copy(enc,1,key,0,kbase);
        var dec=new byte[enc.Length-1-kbase];
        for(int i=0;i<dec.Length;i++) dec[i]=(byte)(enc[1+kbase+i]^key[i%kbase]);
        return dec;
    }
    public static byte[] Encode(byte[] dec, int kbase, byte[] key){
        var enc=new byte[dec.Length+1+kbase]; enc[0]=(byte)kbase; Array.Copy(key,0,enc,1,kbase);
        for(int i=0;i<dec.Length;i++) enc[1+kbase+i]=(byte)(dec[i]^key[i%kbase]);
        return enc;
    }
    public static List<string> TwoHashes(string text){
        var hs=new List<string>();
        foreach(Match m in Regex.Matches(text,"\"([A-Za-z0-9+/]{27}=)\"")){ string h=m.Groups[1].Value; if(!hs.Contains(h)) hs.Add(h); if(hs.Count==2) break; }
        return hs;
    }
    public static bool NoAuth(string text){ try{ var t=ParseTop(text); return t.Count>7 && Unquote(t[7])=="0"; }catch{ return false; } }
    public static string UserNameFromData(string text){ try{ var t=ParseTop(text.TrimStart('﻿')); return t.Count>1?Unquote(t[1]):""; }catch{ return ""; } }
    public static string Sha1(string s){ using(var h=SHA1.Create()) return Convert.ToBase64String(h.ComputeHash(Encoding.UTF8.GetBytes(s))); }
    public static string GuidStr(byte[] id){ try{ return new Guid(id).ToString(); }catch{ return BitConverter.ToString(id).Replace("-",""); } }
    public static string FirstBrace(string s){ int a=s.IndexOf('{'); if(a<0) return null; int depth=0; bool inq=false; for(int i=a;i<s.Length;i++){ char c=s[i]; if(inq){ if(c=='"'){ if(i+1<s.Length&&s[i+1]=='"'){i++; continue;} inq=false; } } else { if(c=='"')inq=true; else if(c=='{')depth++; else if(c=='}'){ depth--; if(depth==0) return s.Substring(a,i-a+1); } } } return null; }
}

class UserInfo { public string Name="",Descr="",Guid=""; public bool Adm; public bool PwdSet; }

// ===================== Файловая база 8.3.x =====================
static class F838 {
    class Pg { public long length; public List<int> pages=new List<int>(); }
    static Pg ObjPage(byte[] b){ var p=new Pg(); p.length=Util.I64(b,16); int i=24; while(true){ int blk=Util.U32(b,i); if(blk==0)break; p.pages.Add(blk); i+=4; if(i>b.Length-4)break; } return p; }
    static byte[] AllPages(FileStream f,List<int> pages,int ps){ var o=new byte[(long)pages.Count*ps]; long i=0; foreach(int blk in pages){ var b=Util.ReadAt(f,(long)blk*ps,ps); Array.Copy(b,0,o,i,ps); i+=ps; } return o; }
    static byte[] CleanBlob(int di,int ds,byte[] buf,out List<int> positions){ var o=new byte[ds]; positions=new List<int>(); int i=0,pos=di*256,next=999; while(next>0){ next=Util.U32(buf,pos); int bs=Util.U16(buf,pos+4); positions.Add(pos+6); Array.Copy(buf,pos+6,o,i,bs); i+=bs; pos=next*256; } var r=new byte[i]; Array.Copy(o,r,i); return r; }
    static void ParseDef(string def,out List<string[]> fields,out int rowSize,out int blockData,out int blockBlob){
        var top=Util.ParseTop(def); var inner=Util.ParseTop(top[2]); fields=new List<string[]>(); rowSize=1;
        foreach(var elr in inner){ string el=elr.Trim(); if(!el.StartsWith("{"))continue; var p=Util.ParseTop(el).Select(Util.Unquote).ToArray();
            int nullable=int.Parse(p[2]),length=int.Parse(p[3]); string ft=p[1]; int size=nullable;
            if(ft=="B")size+=length; else if(ft=="L")size+=1; else if(ft=="N")size+=(length+2)/2; else if(ft=="NC")size+=length*2; else if(ft=="NVC")size+=length*2+2; else if(ft=="RV")size+=16; else if(ft=="I")size+=8; else if(ft=="T")size+=8; else if(ft=="DT")size+=7; else if(ft=="NT")size+=8;
            fields.Add(new string[]{p[0],ft,nullable.ToString(),length.ToString(),size.ToString()}); rowSize+=size; }
        var files=Util.ParseTop(top[5]); blockData=int.Parse(Util.Unquote(files[1])); blockBlob=int.Parse(Util.Unquote(files[2]));
    }
    static string FindDef(FileStream f,int ps){ var root=Util.ReadAt(f,2L*ps,ps); var page=ObjPage(root); var bin=AllPages(f,page.pages,ps); List<int> d; var nums=CleanBlob(1,page.pages.Count*ps,bin,out d); int total=Util.U32(nums,32); var sch=new List<int>(); for(int j=1;j<=total;j++) sch.Add(Util.U32(nums,32+j*4));
        foreach(int tp in sch){ int pos=tp*256,next=Util.U32(bin,pos),slen=Util.U16(bin,pos+4); var sb=new StringBuilder(Encoding.UTF8.GetString(bin,pos+6,slen)); while(next>0){ pos=next*256; next=Util.U32(bin,pos); slen=Util.U16(bin,pos+4); sb.Append(Encoding.UTF8.GetString(bin,pos+6,slen)); } string sdef=sb.ToString(); if(Util.Unquote(Util.ParseTop(sdef)[0]).ToUpper()=="V8USERS") return sdef; }
        throw new Exception("Таблица V8USERS не найдена"); }

    public class Row { public byte[] ID; public string NAME="",DESCR=""; public bool ADM,deleted; public int DP,DS; public string dataText; public List<string> hashes; public byte[] enc,key; public int kbase; }
    public class Db { public string ver; public int ps,blockBlob; public byte[] blob; public List<Row> rows=new List<Row>(); }

    public static Db Read(string path){
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            var hdr=Util.ReadAt(f,0,24); string ver=hdr[8]+"."+hdr[9]+"."+hdr[10]; int ps=Util.U32(hdr,20); if(ps==0)ps=4096;
            var def=FindDef(f,ps); List<string[]> fields; int rowSize,bd,bb; ParseDef(def,out fields,out rowSize,out bd,out bb);
            var dp=ObjPage(Util.ReadAt(f,(long)bd*ps,ps)); var data=AllPages(f,dp.pages,ps);
            var bp=ObjPage(Util.ReadAt(f,(long)bb*ps,ps)); var blob=AllPages(f,bp.pages,ps);
            long n=dp.length/rowSize; var db=new Db{ver=ver,ps=ps,blockBlob=bb,blob=blob};
            for(long i=1;i<n;i++){ int pos=(int)(rowSize*i); var r=new Row(); r.deleted=data[pos]!=0; int fs=0;
                foreach(var fl in fields){ string nm=fl[0],ft=fl[1]; int nullable=int.Parse(fl[2]),size=int.Parse(fl[4]); int p1=pos+1+fs;
                    if(ft=="B"){ if(nm=="ID"){ r.ID=new byte[size-nullable]; Array.Copy(data,p1+nullable,r.ID,0,size-nullable);} }
                    else if(ft=="L"){ if(nm=="ADMROLE") r.ADM=data[p1+nullable]!=0; }
                    else if(ft=="NVC"){ int b0=data[p1+nullable],b1=data[p1+nullable+1]; int ln=Math.Min(size,(b0+b1*256)*2); string sv=Encoding.Unicode.GetString(data,p1+2+nullable,ln).Trim(); if(nm=="NAME")r.NAME=sv; else if(nm=="DESCR")r.DESCR=sv; }
                    else if(ft=="I"){ if(nm=="DATA"){ r.DP=Util.U32(data,p1); r.DS=Util.U32(data,p1+4);} }
                    fs+=size; }
                if(r.DS>0 && !r.deleted){ List<int> pp; var enc=CleanBlob(r.DP,r.DS,blob,out pp); int kb; byte[] key; var dec=Util.Decode(enc,out kb,out key); r.enc=enc; r.key=key; r.kbase=kb; r.dataText=Encoding.UTF8.GetString(dec); r.hashes=Util.TwoHashes(r.dataText); }
                db.rows.Add(r); }
            return db;
        }
    }
    public static string SetPassword(string path,string name,string newpass){
        var db=Read(path); Row t=null; foreach(var r in db.rows){ if(r.deleted||r.NAME=="")continue; if(r.NAME==name){t=r;break;} }
        if(t==null) throw new Exception("Пользователь не найден: "+name);
        if(t.hashes==null||t.hashes.Count==0) throw new Exception("У пользователя нет стандартной аутентификации 1С.");
        string nh=Util.Sha1(newpass.ToUpper());
        string text=t.dataText; foreach(var h in t.hashes) text=text.Replace(h,nh);
        var newDec=Encoding.UTF8.GetBytes(text); var oldDec=Encoding.UTF8.GetBytes(t.dataText);
        if(newDec.Length!=oldDec.Length) throw new Exception("Длина изменилась — отменено.");
        var newEnc=Util.Encode(newDec,t.kbase,t.key);
        int ps=db.ps; List<int> blobPages; byte[] blob2;
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){ var bp=ObjPage(Util.ReadAt(f,(long)db.blockBlob*ps,ps)); blobPages=bp.pages; blob2=AllPages(f,bp.pages,ps); }
        List<int> positions; var cur=CleanBlob(t.DP,t.DS,blob2,out positions);
        if(!cur.SequenceEqual(t.enc)) throw new Exception("Данные в базе отличаются (перечитайте). Отменено.");
        int cb=0; foreach(int p in positions){ for(int i=0;i<250;i++){ if(cb>newEnc.Length-1)break; blob2[p+i]=newEnc[cb]; cb++; } }
        using(var f=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){ cb=0; foreach(int blk in blobPages){ f.Seek((long)blk*ps,SeekOrigin.Begin); f.Write(blob2,cb,ps); cb+=ps; } }
        return "Пользователю «"+name+"» установлен новый пароль. Вход работает без учёта регистра.";
    }
}

// ===================== Файловая база 8.2.14 (порт оригинала; здесь не протестировано) =====================
static class F8214 {
    const int PS=4096;
    class Stor { public int Number; public List<int> DataBlocks=new List<int>(); }
    class Pg { public int length; public List<int> PagesNum=new List<int>(); public List<Stor> St=new List<Stor>(); }
    static Pg ReadPage(FileStream f,byte[] b){
        var p=new Pg(); p.length=Util.U32(b,8); int idx=24;
        while(true){ int blk=Util.U32(b,idx); if(blk==0)break; p.PagesNum.Add(blk); idx+=4; if(idx>PS-4)break; }
        foreach(int blk in p.PagesNum){ var st=new Stor{Number=blk}; var bb=Util.ReadAt(f,(long)blk*PS,PS); int num=Util.U32(bb,0); int k=4; for(int ii=0;ii<num;ii++){ int dp=Util.U32(bb,k); if(dp==0)break; st.DataBlocks.Add(dp); k+=4; if(k>PS-4)break; } p.St.Add(st); }
        return p;
    }
    static byte[] Concat(FileStream f,Pg page){ int tot=0; foreach(var st in page.St) tot+=st.DataBlocks.Count; var o=new byte[(long)PS*tot]; long i=0; foreach(var st in page.St) foreach(int db in st.DataBlocks){ var tb=Util.ReadAt(f,(long)db*PS,PS); Array.Copy(tb,0,o,i,PS); i+=PS; } return o; }
    static byte[] Blob(FileStream f,int blockBlob,int di,int ds){ var bp=ReadPage(f,Util.ReadAt(f,(long)blockBlob*PS,PS)); var buf=Concat(f,bp); var ob=new byte[ds]; int i=0,pos=di*256,next=di; while(next>0){ next=Util.U32(buf,pos); int bs=Util.U16(buf,pos+4); for(int j=0;j<bs;j++) ob[i++]=buf[pos+6+j]; pos=next*256; } return ob; }

    public class Row { public byte[] ID; public string NAME="",DESCR=""; public bool ADM,deleted; public int DP,DS; public string dataText; public List<string> hashes; public byte[] enc,key; public int kbase; }
    public class Db { public string ver; public int blockBlob,blockData; public List<string[]> fields; public int rowSize; public List<Row> rows=new List<Row>(); }

    static void ParseDefAndRead(FileStream f,byte[] bytesBlock,int db,Db outDb){
        var bb=Util.ReadAt(f,(long)db*PS,PS);
        var sb=new StringBuilder(); for(int i=0;i<PS/2;i++){ sb.Append((char)bb[i*2]); }
        string def=Util.FirstBrace(sb.ToString());
        if(def==null) return;
        // имя таблицы
        string tname; try{ tname=Util.Unquote(Util.ParseTop(def)[0]).ToUpper(); }catch{ return; }
        if(tname!="V8USERS") return;
        var top=Util.ParseTop(def); var inner=Util.ParseTop(top[2]); var fields=new List<string[]>(); int rowSize=1;
        foreach(var elr in inner){ string el=elr.Trim(); if(!el.StartsWith("{"))continue; var p=Util.ParseTop(el).Select(Util.Unquote).ToArray(); int nullable=int.Parse(p[2]),length=int.Parse(p[3]); string ft=p[1]; int size=nullable;
            if(ft=="B")size+=length; else if(ft=="L")size+=1; else if(ft=="N")size+=(length+2)/2; else if(ft=="NC")size+=length*2; else if(ft=="NVC")size+=length*2+2; else if(ft=="RV")size+=16; else if(ft=="I")size+=8; else if(ft=="T")size+=8; else if(ft=="DT")size+=7; else if(ft=="NT")size+=8;
            fields.Add(new string[]{p[0],ft,nullable.ToString(),length.ToString(),size.ToString()}); rowSize+=size; }
        var files=Util.ParseTop(top[5]); int bd=int.Parse(Util.Unquote(files[1])), bb2=int.Parse(Util.Unquote(files[2]));
        outDb.fields=fields; outDb.rowSize=rowSize; outDb.blockData=bd; outDb.blockBlob=bb2;
        // читаем записи
        var dpPage=ReadPage(f,Util.ReadAt(f,(long)bd*PS,PS)); var data=Concat(f,dpPage); long n=dpPage.length/rowSize;
        for(long i=1;i<n;i++){ int pos=(int)(rowSize*i); var r=new Row(); r.deleted=data[pos]!=0; int fs=0;
            foreach(var fl in fields){ string nm=fl[0],ft=fl[1]; int nullable=int.Parse(fl[2]),size=int.Parse(fl[4]); int p1=pos+1+fs;
                if(ft=="B"){ if(nm=="ID"){ r.ID=new byte[size-nullable]; Array.Copy(data,p1+nullable,r.ID,0,size-nullable);} }
                else if(ft=="L"){ if(nm=="ADMROLE") r.ADM=data[p1+nullable]!=0; }
                else if(ft=="NVC"){ int b0=data[p1+nullable],b1=data[p1+nullable+1]; int ln=Math.Min(size,(b0+b1*256)*2); string sv=Encoding.Unicode.GetString(data,p1+2+nullable,ln).Trim(); if(nm=="NAME")r.NAME=sv; else if(nm=="DESCR")r.DESCR=sv; }
                else if(ft=="I"){ if(nm=="DATA"){ r.DP=Util.U32(data,p1); r.DS=Util.U32(data,p1+4);} }
                fs+=size; }
            if(r.DS>0 && !r.deleted){ var enc=Blob(f,bb2,r.DP,r.DS); int kb; byte[] key; var dec=Util.Decode(enc,out kb,out key); r.enc=enc; r.key=key; r.kbase=kb; r.dataText=Encoding.UTF8.GetString(dec); r.hashes=Util.TwoHashes(r.dataText); }
            outDb.rows.Add(r); }
    }

    public static Db Read(string path){
        using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){
            var hdr=Util.ReadAt(f,0,24); string ver=hdr[8]+"."+hdr[9]+"."+hdr[10];
            f.Seek(PS,SeekOrigin.Begin); var skip=new byte[PS]; f.Read(skip,0,PS); var root=new byte[PS]; f.Read(root,0,PS);
            var rootPage=ReadPage(f,root);
            var header=new List<int>();
            foreach(var st in rootPage.St){ var buf=new byte[(long)PS*st.DataBlocks.Count]; long i=0; foreach(int db in st.DataBlocks){ var tb=Util.ReadAt(f,(long)db*PS,PS); Array.Copy(tb,0,buf,i,PS); i+=PS; } int num=Util.U32(buf,32); for(int j=0;j<num;j++) header.Add(Util.U32(buf,36+j*4)); }
            var dbo=new Db{ver=ver};
            foreach(int ht in header){ var hp=ReadPage(f,Util.ReadAt(f,(long)ht*PS,PS)); foreach(var st in hp.St) foreach(int db in st.DataBlocks){ ParseDefAndRead(f,null,db,dbo); if(dbo.fields!=null) return dbo; } }
            if(dbo.fields==null) throw new Exception("Таблица V8USERS не найдена (8.2.14).");
            return dbo;
        }
    }
    public static string SetPassword(string path,string name,string newpass){
        var db=Read(path); Row t=null; foreach(var r in db.rows){ if(r.deleted||r.NAME=="")continue; if(r.NAME==name){t=r;break;} }
        if(t==null) throw new Exception("Пользователь не найден: "+name);
        if(t.hashes==null||t.hashes.Count==0) throw new Exception("У пользователя нет стандартной аутентификации 1С.");
        string nh=Util.Sha1(newpass.ToUpper());
        string text=t.dataText; foreach(var h in t.hashes) text=text.Replace(h,nh);
        var newDec=Encoding.UTF8.GetBytes(text); var oldDec=Encoding.UTF8.GetBytes(t.dataText);
        if(newDec.Length!=oldDec.Length) throw new Exception("Длина изменилась — отменено.");
        var newEnc=Util.Encode(newDec,t.kbase,t.key);
        using(var f=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)){
            var bp=ReadPage(f,Util.ReadAt(f,(long)db.blockBlob*PS,PS));
            var pages=new List<int>(); foreach(var st in bp.St) foreach(int d in st.DataBlocks) pages.Add(d);
            var buf=Concat(f,bp);
            int next=t.DP,pos=t.DP*256,ii=0;
            while(next>0){ next=Util.U32(buf,pos); int bs=Util.U16(buf,pos+4); for(int j=0;j<bs;j++){ if(ii>newEnc.Length-1)break; buf[pos+6+j]=newEnc[ii++]; } pos=next*256; }
            int cb=0; foreach(int blk in pages){ f.Seek((long)blk*PS,SeekOrigin.Begin); f.Write(buf,cb,PS); cb+=PS; }
        }
        return "Пользователю «"+name+"» установлен новый пароль (8.2.14). Вход без учёта регистра.";
    }
}

// ===================== Диспетчер файловых баз =====================
static class FileApi {
    public static string Version(string path){ using(var f=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite)){ var h=Util.ReadAt(f,0,24); return h[8]+"."+h[9]+"."+h[10]; } }
    public static List<UserInfo> List(string path,out string ver){ ver=Version(path); var res=new List<UserInfo>();
        if(ver.StartsWith("8.3")){ var db=F838.Read(path); foreach(var r in db.rows){ if(r.deleted||r.NAME=="")continue; res.Add(new UserInfo{Name=r.NAME,Descr=r.DESCR,Adm=r.ADM,Guid=r.ID!=null?Util.GuidStr(r.ID):"",PwdSet=(r.hashes!=null&&r.hashes.Count>0&&!Util.NoAuth(r.dataText))}); } }
        else { var db=F8214.Read(path); foreach(var r in db.rows){ if(r.deleted||r.NAME=="")continue; res.Add(new UserInfo{Name=r.NAME,Descr=r.DESCR,Adm=r.ADM,Guid=r.ID!=null?Util.GuidStr(r.ID):"",PwdSet=(r.hashes!=null&&r.hashes.Count>0&&!Util.NoAuth(r.dataText))}); } }
        return res; }
    public static string Set(string path,string name,string newpass){ string ver=Version(path); return ver.StartsWith("8.3")?F838.SetPassword(path,name,newpass):F8214.SetPassword(path,name,newpass); }
}

// ===================== Клиент-сервер MS SQL / PostgreSQL =====================
static class SqlApi {
    public class SUser { public byte[] ID; public string IDStr="",Name="",Descr=""; public bool Adm; public byte[] Data; public string dataText; public List<string> hashes; public byte[] key; public int kbase; public bool noauth; }
    // MSSQL
    public static List<SUser> ListMs(string conn){ var list=new List<SUser>();
        using(var c=new SqlConnection(conn)){ c.Open(); using(var cmd=new SqlCommand("SELECT [ID],[Name],[Descr],[Data],[AdmRole] FROM [dbo].[v8users] ORDER BY [Name]",c)) using(var rd=cmd.ExecuteReader()){
            while(rd.Read()){ var u=new SUser(); u.ID=(byte[])rd[0]; u.Name=rd.GetString(1); u.Descr=rd.GetString(2); u.Data=(byte[])rd[3]; var adm=(byte[])rd[4]; u.Adm=adm.Length>0&&adm[0]!=0; u.IDStr=new Guid(u.ID).ToString();
                int kb; byte[] key; var dec=Util.Decode(u.Data,out kb,out key); u.key=key; u.kbase=kb; u.dataText=Encoding.UTF8.GetString(dec); u.noauth=Util.NoAuth(u.dataText); u.hashes=Util.TwoHashes(u.dataText); list.Add(u); } } }
        return list; }
    public static int SetMs(string conn,byte[] id,byte[] newData){ using(var c=new SqlConnection(conn)){ c.Open(); using(var cmd=new SqlCommand("UPDATE [dbo].[v8users] SET [Data]=@data WHERE [ID]=@user",c)){ cmd.Parameters.Add(new SqlParameter("@user",SqlDbType.Binary)).Value=id; cmd.Parameters.Add(new SqlParameter("@data",SqlDbType.Binary)).Value=newData; return cmd.ExecuteNonQuery(); } } }
    // список баз данных на сервере MS SQL (без системных)
    public static List<string> ListDatabases(string conn){ var list=new List<string>();
        using(var c=new SqlConnection(conn)){ c.Open(); using(var cmd=new SqlCommand("SELECT name FROM sys.databases WHERE name NOT IN ('master','tempdb','model','msdb') ORDER BY name",c)) using(var rd=cmd.ExecuteReader()){ while(rd.Read()) list.Add(rd.GetString(0)); } }
        return list; }
    // общий расчёт новых байтов (SQL-режим: SHA1 от пароля как есть, в оба слота)
    public static byte[] NewData(SUser u,string newpass,out string err){ err=null; if(u.hashes==null||u.hashes.Count==0){ err="нет стандартной аутентификации"; return null; }
        string nh=Util.Sha1(newpass); string text=u.dataText; foreach(var h in u.hashes) text=text.Replace(h,nh);
        var nd=Encoding.UTF8.GetBytes(text); var od=Encoding.UTF8.GetBytes(u.dataText); if(nd.Length!=od.Length){ err="длина изменилась"; return null; }
        return Util.Encode(nd,u.kbase,u.key); }
}

// ===================== CLI + GUI =====================
static class Program {
    [STAThread]
    static int Main(string[] args){
        if(args.Length>=1 && (args[0].ToLower()=="list"||args[0].ToLower()=="set")) try{ var so=new StreamWriter(Console.OpenStandardOutput(),new UTF8Encoding(false)){AutoFlush=true}; Console.SetOut(so); }catch{}
        if(args.Length>=2 && args[0].ToLower()=="list"){ try{ string ver; var us=FileApi.List(args[1],out ver); Console.WriteLine("Формат "+ver); int c=0; foreach(var u in us){ c++; Console.WriteLine(c+"\t"+u.Name+"\tпароль:"+(u.PwdSet?"есть":"нет")+"\tадм:"+(u.Adm?"да":"")); } Console.WriteLine("Всего: "+c); return 0; }catch(Exception e){ Console.WriteLine("ОШИБКА: "+e.Message); return 1; } }
        if(args.Length>=4 && args[0].ToLower()=="set"){ try{ Console.WriteLine(FileApi.Set(args[1],args[2],args[3])); return 0; }catch(Exception e){ Console.WriteLine("ОШИБКА: "+e.Message); return 1; } }
        Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false); Application.Run(new MainForm()); return 0;
    }
}

class MainForm : Form {
    TextBox tbPath,tbPwd,tbPwdSql; ListView lvFile,lvSql; Label stFile,stSql; ComboBox cbKind;
    TextBox tbHost,tbPort,tbUser,tbUserPwd; ComboBox tbDb; CheckBox cbWinAuth; Label lbUser,lbUserPwd;
    List<SqlApi.SUser> sqlUsers=new List<SqlApi.SUser>();
    public MainForm(){
        Text="Смена пароля 1С — без ограничения 2 ГБ (файловые 8.2/8.3, MS SQL, PostgreSQL)";
        Width=960; Height=620; StartPosition=FormStartPosition.CenterScreen;
        var tabs=new TabControl{Dock=DockStyle.Fill};
        tabs.TabPages.Add(FilePage()); tabs.TabPages.Add(SqlPage());
        Controls.Add(tabs);
    }
    TabPage FilePage(){
        var tp=new TabPage("Файловая ИБ");
        var l=new Label{Text="Файл информационной базы 1С (1Cv8.1CD):",Left=10,Top=10,Width=420};
        tbPath=new TextBox{Left=10,Top=32,Width=630};
        var bB=new Button{Text="Выбрать файл",Left=650,Top=30,Width=120};
        var bL=new Button{Text="Получить список пользователей",Left=775,Top=30,Width=150};
        lvFile=new ListView{Left=10,Top=65,Width=915,Height=330,View=View.Details,FullRowSelect=true,GridLines=true};
        lvFile.Columns.Add("Имя",200); lvFile.Columns.Add("Полное имя",230); lvFile.Columns.Add("Пароль",70); lvFile.Columns.Add("Адм.роль",80); lvFile.Columns.Add("GUID",300);
        var lp=new Label{Text="Новый пароль:",Left=10,Top=408,Width=90}; tbPwd=new TextBox{Left=100,Top=405,Width=240};
        var bS=new Button{Text="Установить выбранному пользователю",Left=350,Top=403,Width=300,BackColor=Color.FromArgb(216,240,216)};
        stFile=new Label{Text="Работайте на КОПИИ базы. База должна быть закрыта в 1С. Пароль узнать нельзя — можно только задать новый.",Left=10,Top=505,Width=930,Height=40,ForeColor=Color.DarkRed};
        bB.Click+=(s,e)=>{ using(var d=new OpenFileDialog()){ d.Filter="Файл базы 1С (*.1CD)|*.1CD|Все файлы|*.*"; if(d.ShowDialog()==DialogResult.OK) tbPath.Text=d.FileName; } };
        bL.Click+=(s,e)=>LoadFile(); bS.Click+=(s,e)=>SetFile();
        tp.Controls.AddRange(new Control[]{l,tbPath,bB,bL,lvFile,lp,tbPwd,bS,stFile}); return tp;
    }
    TabPage SqlPage(){
        var tp=new TabPage("Клиент-серверная ИБ");
        // строка 1: тип СУБД, сервер, порт
        var l1=new Label{Text="Тип СУБД:",Left=10,Top=13,Width=68}; cbKind=new ComboBox{Left=78,Top=10,Width=130,DropDownStyle=ComboBoxStyle.DropDownList}; cbKind.Items.AddRange(new object[]{"MS SQL","PostgreSQL"}); cbKind.SelectedIndex=0;
        var lH=new Label{Text="Сервер:",Left=220,Top=13,Width=52}; tbHost=new TextBox{Left=272,Top=10,Width=200,Text="localhost"};
        var lP=new Label{Text="Порт:",Left=485,Top=13,Width=38}; tbPort=new TextBox{Left=523,Top=10,Width=60};
        // строка 2: Windows-авторизация, логин, пароль
        cbWinAuth=new CheckBox{Text="Windows-авторизация",Left=10,Top=42,Width=180,Checked=true};
        lbUser=new Label{Text="Логин:",Left=220,Top=43,Width=52}; tbUser=new TextBox{Left=272,Top=40,Width=200};
        lbUserPwd=new Label{Text="Пароль:",Left=485,Top=43,Width=52}; tbUserPwd=new TextBox{Left=537,Top=40,Width=180,UseSystemPasswordChar=true};
        // строка 3: получить базы -> выбрать базу -> получить пользователей
        var bDbs=new Button{Text="1. Получить базы",Left=10,Top=70,Width=150,BackColor=Color.FromArgb(222,232,246)};
        var lD=new Label{Text="База:",Left=170,Top=73,Width=38}; tbDb=new ComboBox{Left=208,Top=70,Width=320,DropDownStyle=ComboBoxStyle.DropDown};
        var bL=new Button{Text="2. Получить список пользователей",Left=540,Top=68,Width=240,BackColor=Color.FromArgb(222,232,246)};
        lvSql=new ListView{Left=10,Top=100,Width=915,Height=315,View=View.Details,FullRowSelect=true,MultiSelect=true,GridLines=true};
        lvSql.Columns.Add("Имя",220); lvSql.Columns.Add("Полное имя",240); lvSql.Columns.Add("Пароль/хэш",260); lvSql.Columns.Add("Адм.роль",80); lvSql.Columns.Add("GUID",0);
        var lp=new Label{Text="Новый пароль:",Left=10,Top=428,Width=90}; tbPwdSql=new TextBox{Left=100,Top=425,Width=200};
        var bS=new Button{Text="Установить выбранным",Left=310,Top=423,Width=200,BackColor=Color.FromArgb(216,240,216)};
        stSql=new Label{Text="Порядок: 1) сервер + логин/пароль → «Получить базы»; 2) выбрать базу 1С → «Получить список пользователей». Логин/пароль — пользователь СУБД (не 1С). Для MS SQL на этом же ПК обычно хватает «Windows-авторизация». Работайте на КОПИИ/тестовом сервере.",Left=10,Top=458,Width=930,Height=44,ForeColor=Color.DarkRed};
        // поведение: тип СУБД и Windows-авторизация
        Action apply=()=>{ bool ms=cbKind.SelectedIndex==0; cbWinAuth.Visible=ms; bool byLogin=!(ms&&cbWinAuth.Checked);
            lbUser.Enabled=tbUser.Enabled=lbUserPwd.Enabled=tbUserPwd.Enabled=byLogin;
            if(tbPort.Text.Trim().Length==0||tbPort.Text.Trim()=="5432") tbPort.Text= ms?"":"5432"; };
        cbKind.SelectedIndexChanged+=(s,e)=>apply(); cbWinAuth.CheckedChanged+=(s,e)=>apply(); apply();
        bDbs.Click+=(s,e)=>LoadDatabases(); bL.Click+=(s,e)=>LoadSql(); bS.Click+=(s,e)=>SetSql();
        tp.Controls.AddRange(new Control[]{l1,cbKind,lH,tbHost,lP,tbPort,cbWinAuth,lbUser,tbUser,lbUserPwd,tbUserPwd,bDbs,lD,tbDb,bL,lvSql,lp,tbPwdSql,bS,stSql}); return tp;
    }
    // строка подключения к конкретной базе db
    string BuildConnFor(string db){
        string host=tbHost.Text.Trim(), port=tbPort.Text.Trim(), usr=tbUser.Text.Trim(), pwd=tbUserPwd.Text;
        if(cbKind.SelectedIndex==0){
            string ds = port.Length>0 ? host+","+port : host;
            string s = "Data Source="+ds+";Initial Catalog="+db+";";
            s += cbWinAuth.Checked ? "Integrated Security=true;" : ("User ID="+usr+";Password="+pwd+";");
            return s;
        } else {
            if(port.Length==0) port="5432";
            return "Host="+host+";Port="+port+";Database="+db+";Username="+usr+";Password="+pwd+";";
        }
    }
    // строка подключения к выбранной базе 1С
    string BuildConn(){ return BuildConnFor(tbDb.Text.Trim()); }
    // получить список баз данных на сервере и заполнить выпадающий список
    void LoadDatabases(){
        if(tbHost.Text.Trim().Length==0){ MessageBox.Show("Укажите адрес сервера."); return; }
        try{
            List<string> dbs;
            if(cbKind.SelectedIndex==0) dbs=SqlApi.ListDatabases(BuildConnFor("master"));
            else dbs=PgApi.ListDatabases(BuildConnFor("postgres"));
            string cur=tbDb.Text; tbDb.Items.Clear(); foreach(var d in dbs) tbDb.Items.Add(d);
            if(dbs.Contains(cur)) tbDb.Text=cur;
            stSql.Text="Найдено баз: "+dbs.Count+". Выберите базу 1С и нажмите «Получить список пользователей»."; stSql.ForeColor=Color.DarkGreen;
            if(dbs.Count>0) tbDb.DroppedDown=true;
        }catch(Exception ex){ MessageBox.Show("Не удалось получить список баз:\r\n"+ex.Message,"Ошибка",MessageBoxButtons.OK,MessageBoxIcon.Error); stSql.Text="Ошибка подключения к серверу."; stSql.ForeColor=Color.DarkRed; }
    }
    void LoadFile(){ lvFile.Items.Clear(); string p=tbPath.Text.Trim().Trim('"'); if(!File.Exists(p)){ MessageBox.Show("Укажите существующий файл .1CD"); return; }
        try{ string ver; var us=FileApi.List(p,out ver); foreach(var u in us){ var it=new ListViewItem(u.Name); it.SubItems.Add(u.Descr); it.SubItems.Add(u.PwdSet?"есть":"нет"); it.SubItems.Add(u.Adm?"да":""); it.SubItems.Add(u.Guid); lvFile.Items.Add(it); } stFile.Text="Прочитано: "+us.Count+" (формат "+ver+")"; stFile.ForeColor=Color.DarkGreen; }
        catch(Exception ex){ MessageBox.Show("Ошибка при чтении файла базы:\r\n"+ex.Message,"Ошибка",MessageBoxButtons.OK,MessageBoxIcon.Error); } }
    void SetFile(){ if(lvFile.SelectedItems.Count==0){ MessageBox.Show("Выберите пользователя."); return; } string name=lvFile.SelectedItems[0].Text; string p=tbPath.Text.Trim().Trim('"');
        if(MessageBox.Show("Задать пользователю «"+name+"» новый пароль?\r\nЭто КОПИЯ базы и она закрыта в 1С?","Подтверждение",MessageBoxButtons.YesNo,MessageBoxIcon.Question)!=DialogResult.Yes) return;
        try{ MessageBox.Show(FileApi.Set(p,name,tbPwd.Text),"Готово",MessageBoxButtons.OK,MessageBoxIcon.Information); LoadFile(); }catch(Exception ex){ MessageBox.Show("Не выполнено:\r\n"+ex.Message,"Ошибка",MessageBoxButtons.OK,MessageBoxIcon.Error); } }
    void LoadSql(){ lvSql.Items.Clear(); sqlUsers.Clear();
        if(tbHost.Text.Trim().Length==0||tbDb.Text.Trim().Length==0){ MessageBox.Show("Укажите сервер и имя базы данных."); return; }
        string conn=BuildConn();
        try{ if(cbKind.SelectedIndex==0) sqlUsers=SqlApi.ListMs(conn); else sqlUsers=PgApi.List(conn);
            foreach(var u in sqlUsers){ if(string.IsNullOrEmpty(u.Name))continue; var it=new ListViewItem(u.Name); it.SubItems.Add(u.Descr); it.SubItems.Add(u.noauth?"нет авторизации 1С":(u.hashes.Count>0?u.hashes[0]:"")); it.SubItems.Add(u.Adm?"да":""); it.SubItems.Add(u.IDStr); it.Tag=u; lvSql.Items.Add(it); }
            stSql.Text="Прочитано: "+sqlUsers.Count; stSql.ForeColor=Color.DarkGreen; }
        catch(Exception ex){ MessageBox.Show("Ошибка подключения/чтения:\r\n"+ex.Message,"Ошибка",MessageBoxButtons.OK,MessageBoxIcon.Error); } }
    void SetSql(){ if(lvSql.SelectedItems.Count==0){ MessageBox.Show("Выберите пользователей."); return; }
        if(MessageBox.Show("Изменение базы данных рискованно. Делайте только на КОПИИ/тестовом сервере.\r\nУстановить новый пароль выбранным пользователям?","ВНИМАНИЕ",MessageBoxButtons.YesNo,MessageBoxIcon.Warning)!=DialogResult.Yes) return;
        string conn=BuildConn(); var done=new List<string>();
        try{ foreach(ListViewItem it in lvSql.SelectedItems){ var u=(SqlApi.SUser)it.Tag; string err; var nd=SqlApi.NewData(u,tbPwdSql.Text,out err); if(nd==null)continue;
                if(cbKind.SelectedIndex==0) SqlApi.SetMs(conn,u.ID,nd); else PgApi.Set(conn,u.IDStr,nd); done.Add(u.Name); }
            MessageBox.Show(done.Count>0?("Пароль установлен для:\r\n"+string.Join("\r\n",done)):"Никому не изменён (нет авторизации 1С).","Готово",MessageBoxButtons.OK,MessageBoxIcon.Information); LoadSql(); }
        catch(Exception ex){ MessageBox.Show("Ошибка записи:\r\n"+ex.Message,"Ошибка",MessageBoxButtons.OK,MessageBoxIcon.Error); } }
}
