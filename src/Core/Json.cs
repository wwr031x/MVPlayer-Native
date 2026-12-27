// JSON 辅助：基于 System.Web.Script.Serialization.JavaScriptSerializer。
// 目标是把「层层 as Dictionary<string,object>」的样板代码收起来。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Web.Script.Serialization;

namespace MVPlayerNative.Core
{
    /// <summary>只读 JSON 节点访问器（包装 Dictionary / object[] / 标量）。</summary>
    public sealed class J
    {
        private static readonly JavaScriptSerializer Ser = new JavaScriptSerializer { MaxJsonLength = int.MaxValue };

        private readonly object _v;

        private J(object v) { _v = v; }

        public static J Parse(string json)
        {
            if (string.IsNullOrEmpty(json)) return new J(null);
            try { return new J(Ser.Deserialize<object>(json)); }
            catch { return new J(null); }
        }

        public static J Wrap(object v) { return new J(v); }

        public static string ToJson(object v)
        {
            try { return Ser.Serialize(v); } catch { return "{}"; }
        }

        public bool IsNull { get { return _v == null; } }
        public bool IsArray { get { return _v is object[]; } }

        public object Raw { get { return _v; } }

        /// <summary>按点路径取值：j["result"]["songs"] 写成 j.At("result.songs")。</summary>
        public J At(string path)
        {
            var cur = _v;
            if (cur == null || string.IsNullOrEmpty(path)) return new J(cur);
            foreach (var part in path.Split('.'))
            {
                if (cur == null) return new J(null);
                var d = cur as Dictionary<string, object>;
                if (d != null)
                {
                    object next;
                    if (!d.TryGetValue(part, out next)) return new J(null);
                    cur = next;
                    continue;
                }
                // 数组上用数字下标
                var arr = cur as object[];
                int idx;
                if (arr != null && int.TryParse(part, out idx))
                {
                    if (idx < 0 || idx >= arr.Length) return new J(null);
                    cur = arr[idx];
                    continue;
                }
                return new J(null);
            }
            return new J(cur);
        }

        public J this[string key] { get { return At(key); } }

        public IEnumerable<J> Items
        {
            get
            {
                var arr = _v as object[];
                if (arr == null) yield break;
                foreach (var o in arr) yield return new J(o);
            }
        }

        /// <summary>要多次遍历数组时用它（Items 是迭代器，每次 foreach 都会重建）。</summary>
        public List<J> ItemsList()
        {
            var list = new List<J>();
            var arr = _v as object[];
            if (arr == null) return list;
            for (int i = 0; i < arr.Length; i++) list.Add(new J(arr[i]));
            return list;
        }

        public int Count
        {
            get
            {
                var arr = _v as object[];
                if (arr != null) return arr.Length;
                var d = _v as Dictionary<string, object>;
                if (d != null) return d.Count;
                if (_v == null) return 0;
                return 1;
            }
        }

        public string Str(string path)
        {
            var n = At(path);
            if (n._v == null) return "";
            if (n._v is string) return (string)n._v;
            if (n._v is Dictionary<string, object> || n._v is object[]) return "";
            return Convert.ToString(n._v, CultureInfo.InvariantCulture);
        }

        public string Str()
        {
            if (_v == null) return "";
            if (_v is string) return (string)_v;
            if (_v is Dictionary<string, object> || _v is object[]) return "";
            return Convert.ToString(_v, CultureInfo.InvariantCulture);
        }

        public long Long(string path)
        {
            return ToLong(At(path)._v);
        }

        public long Long() { return ToLong(_v); }

        public double Dbl(string path)
        {
            var n = At(path);
            if (n._v == null) return 0;
            double d;
            if (n._v is double) return (double)n._v;
            return double.TryParse(Convert.ToString(n._v, CultureInfo.InvariantCulture),
                NumberStyles.Any, CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        public double Dbl()
        {
            if (_v == null) return 0;
            if (_v is double) return (double)_v;
            double d;
            return double.TryParse(Convert.ToString(_v, CultureInfo.InvariantCulture),
                NumberStyles.Any, CultureInfo.InvariantCulture, out d) ? d : 0;
        }

        public bool Bool(string path)
        {
            var n = At(path);
            if (n._v == null) return false;
            if (n._v is bool) return (bool)n._v;
            var s = Convert.ToString(n._v, CultureInfo.InvariantCulture);
            return s == "1" || s.Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        private static long ToLong(object o)
        {
            if (o == null) return 0;
            if (o is int) return (int)o;
            if (o is long) return (long)o;
            if (o is double) return (long)(double)o;
            if (o is bool) return ((bool)o) ? 1 : 0;
            long n;
            var s = Convert.ToString(o, CultureInfo.InvariantCulture);
            if (long.TryParse(s, out n)) return n;
            double d;
            if (double.TryParse(s, NumberStyles.Any, CultureInfo.InvariantCulture, out d)) return (long)d;
            return 0;
        }

        /// <summary>取字符串数组（平台返回 artists[].name / singer[].name 这类）。</summary>
        public List<string> StrList(string path, string field = "name")
        {
            var list = new List<string>();
            foreach (var it in At(path).Items)
            {
                var s = string.IsNullOrEmpty(field) ? it.Str() : it.Str(field);
                if (!string.IsNullOrEmpty(s)) list.Add(s);
            }
            return list;
        }

        public override string ToString() { return Str(); }
    }
}
