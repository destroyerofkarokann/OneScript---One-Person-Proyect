using System;
using System.Reflection;

public class ApiProbe : ScriptBehaviour
{
    public override void Start()
    {
        var t = Input.GetType();
        Print("APIPROBE TYPE " + t.FullName);
        foreach (var m in t.GetMembers(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static))
        {
            Print("APIPROBE " + m.MemberType + " " + m.Name);
        }
    }
}