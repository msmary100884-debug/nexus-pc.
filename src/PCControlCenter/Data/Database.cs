using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Data.Sqlite;
using PCControlCenter.Core;

namespace PCControlCenter.Data
{
    public class HistoryRow { public long Id { get; set; } public string Time { get; set; } public string Type { get; set; } public string Summary { get; set; } public string Details { get; set; } }
    public class ChangeRow { public long Id { get; set; } public string Time { get; set; } public string Kind { get; set; } public string Target { get; set; } public string Name { get; set; } public string OldValue { get; set; } public string NewValue { get; set; } public bool Undone { get; set; } }
    public class BenchRow { public long Id { get; set; } public string Time { get; set; } public string Label { get; set; } public double CpuSingle { get; set; } public double CpuMulti { get; set; } public double Mem { get; set; } public double DiskW { get; set; } public double DiskR { get; set; } }

    /// <summary>Local SQLite storage (settings, scan history, reversible-change journal, benchmarks, game profiles). Nothing leaves the PC.</summary>
    public static class Db
    {
        static readonly object L = new object();
        public static string Dir { get; } = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PCControlCenter");
        static string Conn => "Data Source=" + Path.Combine(Dir, "data.db");

        public static void Init()
        {
            Directory.CreateDirectory(Dir);
            Exec(@"CREATE TABLE IF NOT EXISTS settings(k TEXT PRIMARY KEY, v TEXT);
                   CREATE TABLE IF NOT EXISTS history(id INTEGER PRIMARY KEY AUTOINCREMENT, ts TEXT, type TEXT, summary TEXT, details TEXT);
                   CREATE TABLE IF NOT EXISTS changes(id INTEGER PRIMARY KEY AUTOINCREMENT, ts TEXT, kind TEXT, target TEXT, name TEXT, oldv TEXT, newv TEXT, undone INTEGER DEFAULT 0);
                   CREATE TABLE IF NOT EXISTS bench(id INTEGER PRIMARY KEY AUTOINCREMENT, ts TEXT, label TEXT, cs REAL, cm REAL, mem REAL, dw REAL, dr REAL);
                   CREATE TABLE IF NOT EXISTS gameprofiles(game TEXT PRIMARY KEY, json TEXT);");
        }

        static void Exec(string sql, params (string, object)[] ps)
        {
            lock (L) using (var c = new SqliteConnection(Conn)) { c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql; foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value); cmd.ExecuteNonQuery(); }
        }
        static T Scalar<T>(string sql, T def, params (string, object)[] ps)
        {
            lock (L) using (var c = new SqliteConnection(Conn))
            {
                c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql; foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
                var r = cmd.ExecuteScalar(); if (r == null || r is DBNull) return def; return (T)Convert.ChangeType(r, typeof(T));
            }
        }
        static List<T> Query<T>(string sql, Func<SqliteDataReader, T> map, params (string, object)[] ps)
        {
            var list = new List<T>();
            lock (L) using (var c = new SqliteConnection(Conn))
            {
                c.Open(); using var cmd = c.CreateCommand(); cmd.CommandText = sql; foreach (var (n, v) in ps) cmd.Parameters.AddWithValue(n, v ?? DBNull.Value);
                using var r = cmd.ExecuteReader(); while (r.Read()) list.Add(map(r));
            }
            return list;
        }

        public static string GetSetting(string k, string def) => Scalar<string>("SELECT v FROM settings WHERE k=$k", def, ("$k", k));
        public static void SetSetting(string k, string v) => Exec("INSERT INTO settings(k,v) VALUES($k,$v) ON CONFLICT(k) DO UPDATE SET v=$v", ("$k", k), ("$v", v));

        public static void AddHistory(string type, string summary, string details = "") =>
            Exec("INSERT INTO history(ts,type,summary,details) VALUES($t,$ty,$s,$d)", ("$t", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")), ("$ty", type), ("$s", summary), ("$d", details));
        public static List<HistoryRow> History(int n = 200) => Query("SELECT id,ts,type,summary,details FROM history ORDER BY id DESC LIMIT " + n,
            r => new HistoryRow { Id = r.GetInt64(0), Time = r.GetString(1), Type = r.GetString(2), Summary = r.GetString(3), Details = r.IsDBNull(4) ? "" : r.GetString(4) });

        public static long AddChange(string kind, string target, string name, string oldV, string newV)
        {
            Exec("INSERT INTO changes(ts,kind,target,name,oldv,newv) VALUES($t,$k,$tg,$n,$o,$nv)", ("$t", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss")), ("$k", kind), ("$tg", target), ("$n", name), ("$o", oldV), ("$nv", newV));
            return Scalar<long>("SELECT max(id) FROM changes", 0);
        }
        public static List<ChangeRow> Changes(int n = 200) => Query("SELECT id,ts,kind,target,name,oldv,newv,undone FROM changes ORDER BY id DESC LIMIT " + n,
            r => new ChangeRow { Id = r.GetInt64(0), Time = r.GetString(1), Kind = r.GetString(2), Target = r.GetString(3), Name = r.GetString(4), OldValue = r.IsDBNull(5) ? null : r.GetString(5), NewValue = r.IsDBNull(6) ? null : r.GetString(6), Undone = r.GetInt32(7) == 1 });
        public static void MarkUndone(long id) => Exec("UPDATE changes SET undone=1 WHERE id=$i", ("$i", id));

        public static void AddBench(string label, double cs, double cm, double mem, double dw, double dr) =>
            Exec("INSERT INTO bench(ts,label,cs,cm,mem,dw,dr) VALUES($t,$l,$a,$b,$c,$d,$e)", ("$t", DateTime.Now.ToString("yyyy-MM-dd HH:mm")), ("$l", label), ("$a", cs), ("$b", cm), ("$c", mem), ("$d", dw), ("$e", dr));
        public static List<BenchRow> Bench() => Query("SELECT id,ts,label,cs,cm,mem,dw,dr FROM bench ORDER BY id DESC LIMIT 100",
            r => new BenchRow { Id = r.GetInt64(0), Time = r.GetString(1), Label = r.GetString(2), CpuSingle = r.GetDouble(3), CpuMulti = r.GetDouble(4), Mem = r.GetDouble(5), DiskW = r.GetDouble(6), DiskR = r.GetDouble(7) });

        public static string GetGameProfile(string game) => Scalar<string>("SELECT json FROM gameprofiles WHERE game=$g", null, ("$g", game));
        public static void SetGameProfile(string game, string json) => Exec("INSERT INTO gameprofiles(game,json) VALUES($g,$j) ON CONFLICT(game) DO UPDATE SET json=$j", ("$g", game), ("$j", json));
    }
}
