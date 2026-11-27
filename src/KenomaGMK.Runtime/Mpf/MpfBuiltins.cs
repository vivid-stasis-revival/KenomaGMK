using System.Globalization;

namespace KenomaGMK.Runtime.Mpf;

/// <summary>两个宿主共用的数值、字符串及容器函数。容器写操作计入当前脚本预算。</summary>
internal static class MpfBuiltins
{
    static double Num(object? value) => value is double d && double.IsFinite(d)
        ? d : throw new InvalidDataException("TypeError: numeric argument required.");
    static void Count(string name, object?[] args, int min, int max)
    {
        if (args.Length < min || args.Length > max)
            throw new InvalidDataException("TypeError: " + name + " expects " + min + (min == max ? "" : ".." + max) + " arguments.");
    }
    internal static object? Invoke(MpfScriptLanguage.Context context, string function, object?[] a)
    {
        static List<object?> ArrayArg(object?[] a, int i) =>
            a[i] as List<object?> ?? throw new InvalidDataException("TypeError: array argument required.");
        static Dictionary<string, object?> StructArg(object? value) =>
            value as Dictionary<string, object?> ?? throw new InvalidDataException("TypeError: struct argument required.");
        static string FieldName(object? value) =>
            value as string ?? throw new InvalidDataException("TypeError: struct field name must be a string.");
        static string Format(object? arg) =>
            arg is double number ? number.ToString("G", CultureInfo.InvariantCulture) : arg?.ToString() ?? "undefined";
        switch (function)
        {
            case "sin":
                Count(function, a, 1, 1);
                return Math.Sin(Num(a[0]));
            case "cos":
                Count(function, a, 1, 1);
                return Math.Cos(Num(a[0]));
            case "tan":
                Count(function, a, 1, 1);
                return Math.Tan(Num(a[0]));
            case "abs":
                Count(function, a, 1, 1);
                return Math.Abs(Num(a[0]));
            case "floor":
                Count(function, a, 1, 1);
                return Math.Floor(Num(a[0]));
            case "ceil":
                Count(function, a, 1, 1);
                return Math.Ceiling(Num(a[0]));
            case "min":
                Count(function, a, 2, 2);
                return Math.Min(Num(a[0]), Num(a[1]));
            case "max":
                Count(function, a, 2, 2);
                return Math.Max(Num(a[0]), Num(a[1]));
            case "clamp":
                Count(function, a, 3, 3);
                return Math.Clamp(Num(a[0]), Num(a[1]), Num(a[2]));
            case "to_str":
                Count(function, a, 1, 1);
                return Format(a[0]);
            case "str_cat":
                {
                    Count(function, a, 2, 2);
                    string left = Format(a[0]), right = Format(a[1]);
                    context.Allocate(checked(left.Length + right.Length));
                    return left + right;
                }
            case "array_create":
                {
                    Count(function, a, 1, 1);
                    double count = Num(a[0]);
                    if (count < 0 || count > 100_000 || Math.Truncate(count) != count) throw new InvalidDataException("IndexError: array size is out of range.");
                    context.Allocate((int)count);
                    return Enumerable.Repeat<object?>(0d, (int)count).ToList();
                }
            case "array_length":
                Count(function, a, 1, 1);
                return (double)ArrayArg(a, 0).Count;
            case "array_contains":
                Count(function, a, 2, 2);
                return ArrayArg(a, 0).Contains(a[1]) ? 1d : 0d;
            case "array_push":
                {
                    Count(function, a, 2, 2);
                    var array = ArrayArg(a, 0);
                    if (array.Count >= 100_000) throw new InvalidDataException("IndexError: array exceeds 100000 elements.");
                    context.Allocate(1);
                    array.Add(a[1]);
                    return null; // 1.14.2 原地修改数组并返回 undefined。
                }
            case "array_insert":
                {
                    Count(function, a, 3, 3);
                    var array = ArrayArg(a, 0);
                    double raw = Num(a[2]);
                    if (raw < 0 || raw > array.Count || Math.Truncate(raw) != raw || array.Count >= 100_000)
                        throw new InvalidDataException("IndexError: cannot insert into array.");
                    context.Allocate(1);
                    array.Insert((int)raw, a[1]);
                    return array;
                }
            case "array_pop":
                {
                    Count(function, a, 1, 1);
                    var array = ArrayArg(a, 0);
                    if (array.Count == 0) throw new InvalidDataException("IndexError: array is empty.");
                    object? result = array[^1];
                    array.RemoveAt(array.Count - 1);
                    return result;
                }
            case "array_sort":
                {
                    Count(function, a, 2, 2);
                    var array = ArrayArg(a, 0);
                    bool ascending = Num(a[1]) > 0;
                    array.Sort((x, y) => x is double n1 && y is double n2
                        ? n1.CompareTo(n2) * (ascending ? 1 : -1)
                        : string.Compare(Format(x), Format(y), StringComparison.Ordinal) * (ascending ? 1 : -1));
                    return array;
                }
            case "struct_create":
                Count(function, a, 0, 0);
                context.Allocate(1);
                return new Dictionary<string, object?>(StringComparer.Ordinal);
            case "struct_get":
                Count(function, a, 2, 2);
                return StructArg(a[0]).GetValueOrDefault(FieldName(a[1]));
            case "struct_exists":
                Count(function, a, 2, 2);
                return StructArg(a[0]).ContainsKey(FieldName(a[1])) ? 1d : 0d;
            case "struct_set":
                {
                    Count(function, a, 3, 3);
                    var fields = StructArg(a[0]);
                    string key = FieldName(a[1]);
                    if (!fields.ContainsKey(key)) context.Allocate(checked(key.Length + 1));
                    fields[key] = a[2];
                    return null;
                }
            case "struct_get_names":
                {
                    Count(function, a, 1, 1);
                    var fields = StructArg(a[0]);
                    context.Allocate(fields.Count);
                    return fields.Keys.Cast<object?>().ToList();
                }
            case "random":
                Count(function, a, 1, 1);
                return context.Random.NextDouble() * Num(a[0]);
            case "irandom":
                Count(function, a, 1, 1);
                double upper = Num(a[0]);
                if (upper < 0 || upper > int.MaxValue - 1 || Math.Truncate(upper) != upper)
                    throw new InvalidDataException("ValueError: invalid irandom upper bound.");
                return (double)context.Random.Next((int)upper + 1);
            case "random_set_seed":
                Count(function, a, 1, 1);
                context.Random.SetSeed(unchecked((int)Num(a[0])));
                return 0d;
            case "ease":
                Count(function, a, 4, 4);
                if (a[0] is not string { Length: > 0 and <= 128 } easing || !Core.Easings.IsKnown(easing))
                    throw new InvalidDataException("NameError: unknown easing.");
                return Num(a[1]) + (Num(a[2]) - Num(a[1])) * Core.Easings.Eval(easing, Num(a[3]));
            default:
                return context.Function(function, a);
        }
    }
}


/// <summary>同一播放实例中的所有脚本共用此序列。WarnRandom 等离线诊断在首次取值时收到通知。</summary>
internal sealed class MpfRandomStream(Action? firstDraw)
{
    Random generator = new(0);
    Action? notice = firstDraw;

    internal void SetSeed(int seed) => generator = new(seed);
    internal double NextDouble()
    {
        Notify();
        return generator.NextDouble();
    }
    internal int Next(int maxExclusive)
    {
        Notify();
        return generator.Next(maxExclusive);
    }
    void Notify()
    {
        notice?.Invoke();
        notice = null;
    }
}
