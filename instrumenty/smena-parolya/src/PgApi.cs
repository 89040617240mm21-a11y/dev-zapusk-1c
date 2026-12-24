// PostgreSQL-режим (через Npgsql 3.2.7 для .NET Framework). Компилируется с /r:Npgsql.dll.
using System;
using System.Collections.Generic;
using System.Text;
using Npgsql;

static class PgApi {
    public static List<SqlApi.SUser> List(string conn){
        var list=new List<SqlApi.SUser>();
        using(var c=new NpgsqlConnection(conn)){ c.Open();
            using(var cmd=new NpgsqlCommand("SELECT id, encode(id,'hex') as idstr, CAST(name AS VARCHAR(64)) AS name, CAST(descr AS VARCHAR(128)) AS descr, data, admrole FROM public.v8users",c))
            using(var rd=cmd.ExecuteReader()){
                while(rd.Read()){
                    var u=new SqlApi.SUser();
                    u.ID=(byte[])rd[0]; u.IDStr=rd.GetString(1); u.Name=rd.GetString(2); u.Descr=rd.GetString(3);
                    u.Data=(byte[])rd[4]; u.Adm=rd.GetBoolean(5);
                    int kb; byte[] key; var dec=Util.Decode(u.Data,out kb,out key); u.key=key; u.kbase=kb;
                    u.dataText=Encoding.UTF8.GetString(dec); u.noauth=Util.NoAuth(u.dataText); u.hashes=Util.TwoHashes(u.dataText);
                    list.Add(u);
                }
            }
        }
        return list;
    }
    // список баз данных на сервере PostgreSQL (без шаблонных)
    public static List<string> ListDatabases(string conn){
        var list=new List<string>();
        using(var c=new NpgsqlConnection(conn)){ c.Open();
            using(var cmd=new NpgsqlCommand("SELECT datname FROM pg_database WHERE datistemplate=false ORDER BY datname",c))
            using(var rd=cmd.ExecuteReader()){ while(rd.Read()) list.Add(rd.GetString(0)); }
        }
        return list;
    }
    public static int Set(string conn,string idStr,byte[] newData){
        using(var c=new NpgsqlConnection(conn)){ c.Open();
            using(var cmd=new NpgsqlCommand("UPDATE public.v8users SET data=@NewData WHERE id=decode(@id,'hex')",c)){
                cmd.Parameters.AddWithValue("NewData",newData);
                cmd.Parameters.AddWithValue("id",idStr);
                return cmd.ExecuteNonQuery();
            }
        }
    }
}
