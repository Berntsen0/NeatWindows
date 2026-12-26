// The way into Explorer: a DLL with the one native function that Windows' XAML diagnostics calls.
// C# cannot make such a function, but the IL assembler that ships with Windows can. It carries
// Inside.cs, compiled, as a resource, and passes the call on to it. Built by build.ps1.
.assembly extern mscorlib { .publickeytoken = (B7 7A 5C 56 19 34 E0 89) .ver 4:0:0:0 }
.assembly NeatWindowsTaskbar { .ver 1:0:0:0 }
.mresource public inside.dll { }
.module NeatWindowsTaskbar.dll
.corflags 0x00000000
.vtfixup [1] int64 fromunmanaged at VT_01
.data VT_01 = int64(0)

.class public abstract sealed Door extends [mscorlib]System.Object
{
  .method public static int32 modopt([mscorlib]System.Runtime.CompilerServices.CallConvStdcall)
    DllGetClassObject(native int 'clsid', native int 'iid', native int 'result') cil managed
  {
    .vtentry 1 : 1
    .export [1] as DllGetClassObject
    .maxstack 6
    .locals init (class [mscorlib]System.IO.Stream 'stream', uint8[] 'bytes', object[] 'arguments', int32 'code')
    .try
    {
      ldtoken Door
      call class [mscorlib]System.Type [mscorlib]System.Type::GetTypeFromHandle(valuetype [mscorlib]System.RuntimeTypeHandle)
      callvirt instance class [mscorlib]System.Reflection.Assembly [mscorlib]System.Type::get_Assembly()
      ldstr "inside.dll"
      callvirt instance class [mscorlib]System.IO.Stream [mscorlib]System.Reflection.Assembly::GetManifestResourceStream(string)
      stloc.0
      ldloc.0
      callvirt instance int64 [mscorlib]System.IO.Stream::get_Length()
      conv.ovf.i
      newarr [mscorlib]System.Byte
      stloc.1
      ldloc.0
      ldloc.1
      ldc.i4.0
      ldloc.1
      ldlen
      conv.i4
      callvirt instance int32 [mscorlib]System.IO.Stream::Read(uint8[], int32, int32)
      pop
      ldc.i4.3
      newarr [mscorlib]System.Object
      stloc.2
      ldloc.2
      ldc.i4.0
      ldarg.0
      box [mscorlib]System.IntPtr
      stelem.ref
      ldloc.2
      ldc.i4.1
      ldarg.1
      box [mscorlib]System.IntPtr
      stelem.ref
      ldloc.2
      ldc.i4.2
      ldarg.2
      box [mscorlib]System.IntPtr
      stelem.ref
      ldloc.1
      call class [mscorlib]System.Reflection.Assembly [mscorlib]System.Reflection.Assembly::Load(uint8[])
      ldstr "NeatWindows.TaskbarInside"
      ldc.i4.1
      callvirt instance class [mscorlib]System.Type [mscorlib]System.Reflection.Assembly::GetType(string, bool)
      ldstr "GetClass"
      callvirt instance class [mscorlib]System.Reflection.MethodInfo [mscorlib]System.Type::GetMethod(string)
      ldnull
      ldloc.2
      callvirt instance object [mscorlib]System.Reflection.MethodBase::Invoke(object, object[])
      unbox.any [mscorlib]System.Int32
      stloc.3
      leave.s done
    }
    catch [mscorlib]System.Object
    {
      pop
      ldc.i4 0x80004005
      stloc.3
      leave.s done
    }
    done: ldloc.3
    ret
  }
}
