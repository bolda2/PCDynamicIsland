using System.Reflection;
namespace Xunit {
 [AttributeUsage(AttributeTargets.Method)] public class FactAttribute:Attribute{}
 [AttributeUsage(AttributeTargets.Method)] public class TheoryAttribute:FactAttribute{}
 [AttributeUsage(AttributeTargets.Method,AllowMultiple=true)] public class InlineDataAttribute:Attribute{ public object?[] D; public InlineDataAttribute(params object?[] d){D=d;} }
 public class XunitException:Exception{ public XunitException(string m):base(m){} }
 public static class Assert {
  public static void Equal<T>(T e,T a){ if(e is System.Collections.IEnumerable ee && a is System.Collections.IEnumerable aa && e is not string){ if(!ee.Cast<object>().SequenceEqual(aa.Cast<object>())) throw new XunitException("Sequence differs"); return; } if(!EqualityComparer<T>.Default.Equals(e,a)) throw new XunitException($"Equal failed: expected <{e}> actual <{a}>"); }
  public static void Equal(double e,double a,int p){ if(Math.Round(e,p)!=Math.Round(a,p)) throw new XunitException($"Equal failed: expected <{e}> actual <{a}>"); }
  public static void Equal<T>(IEnumerable<T> e,IEnumerable<T> a){ if(!e.SequenceEqual(a)) throw new XunitException($"Sequence differs: [{string.Join(",",e)}] vs [{string.Join(",",a)}]"); }
  public static void True(bool b,string? m=null){ if(!b) throw new XunitException("True failed "+m); }
  public static void False(bool b,string? m=null){ if(b) throw new XunitException("False failed "+m); }
  public static void Null(object? o){ if(o!=null) throw new XunitException("Null failed: "+o); }
  public static void NotNull(object? o){ if(o==null) throw new XunitException("NotNull failed"); }
  public static T Single<T>(IEnumerable<T> c){ var l=c.ToList(); if(l.Count!=1) throw new XunitException("Single failed, count "+l.Count); return l[0]; }
  public static void Empty(System.Collections.IEnumerable c){ if(c.Cast<object>().Any()) throw new XunitException("Empty failed"); }
  public static void Contains(string sub,string s){ if(!s.Contains(sub)) throw new XunitException($"Contains failed: '{sub}' not in '{s}'"); }
  public static void Contains<T>(T x,IEnumerable<T> c){ if(!c.Contains(x)) throw new XunitException("Contains failed: "+x); }
  public static void Contains<T>(IEnumerable<T> c,Predicate<T> p){ if(!c.Any(i=>p(i))) throw new XunitException("Contains(pred) failed"); }
 }
}
namespace PCDynamicIsland.Tests { internal static class Sta { public static void Run(Action a)=>a(); } 
 public static class Runner { public static int Main2(){ int pass=0,fail=0;
  foreach(var t in typeof(Runner).Assembly.GetTypes().Where(t=>t.Namespace=="PCDynamicIsland.Tests"&&t.GetMethods().Any(m=>m.GetCustomAttribute<Xunit.FactAttribute>()!=null))){
   foreach(var m in t.GetMethods().Where(m=>m.GetCustomAttribute<Xunit.FactAttribute>()!=null)){
    var sets=m.GetCustomAttributes<Xunit.InlineDataAttribute>().Select(a=>a.D).ToList(); if(sets.Count==0) sets.Add(Array.Empty<object?>());
    foreach(var d in sets){ try{ var o=m.IsStatic?null:Activator.CreateInstance(t); var ps=m.GetParameters(); var args=d.Select((x,i)=>x==null?null:Convert.ChangeType(x,Nullable.GetUnderlyingType(ps[i].ParameterType)??ps[i].ParameterType)).ToArray(); m.Invoke(o,args); pass++; }
     catch(Exception e){ fail++; var ie=e is TargetInvocationException?e.InnerException!:e; Console.WriteLine($"FAIL {t.Name}.{m.Name}({string.Join(",",d)}): {ie.GetType().Name}: {ie.Message}"); } } } }
  Console.WriteLine($"passed {pass}, failed {fail}"); return fail; } } }
