using System;
using System.Globalization;
using System.Linq;

namespace Il2CppDumper.Saves
{
    /// <summary>Turns text typed by the user into a MessagePack value of a save type; errors are Korean sentences.</summary>
    public static class SaveValues
    {
        public const string OutOfRange = "값이 형식 범위를 벗어났습니다";
        public const string NotNumber = "숫자를 읽지 못했습니다";
        public const string Comma = "소수점은 마침표(.)로 입력하세요";
        public const string NotInList = "목록에 없는 값입니다";
        public const string NotBool = "true 또는 false를 입력하세요";
        public const string NotEditable = "이 형식은 고칠 수 없습니다";

        /// <returns>Null on success, else why the text is refused.</returns>
        public static string Parse(SaveType type, string text, out MsgValue value)
        {
            value = null;
            var t = (text ?? "").Trim();
            switch (type.Kind)
            {
                case SaveKind.Integer:
                {
                    if (!Int128.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v))
                    {
                        return NotNumber;
                    }
                    if (v < type.Min || v > type.Max)
                    {
                        return OutOfRange;
                    }
                    value = MsgValue.FromInt(v);
                    return null;
                }
                case SaveKind.Enum:
                {
                    var named = type.Enum.Members.Where(m => m.Name == t).Select(m => (Int128?)m.Value).FirstOrDefault();
                    Int128 v;
                    if (named is { } n)
                    {
                        v = n;
                    }
                    else if (!Int128.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out v))
                    {
                        return NotInList;
                    }
                    else if (!type.Enum.IsFlags && type.Enum.Members.All(m => m.Value != v))
                    {
                        return NotInList;
                    }
                    if (v < type.Min || v > type.Max)
                    {
                        return OutOfRange;
                    }
                    value = MsgValue.FromInt(v);
                    return null;
                }
                case SaveKind.Double:
                case SaveKind.Single:
                {
                    if (t.Contains(','))
                    {
                        return Comma;
                    }
                    if (!double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    {
                        return NotNumber;
                    }
                    if (type.Kind == SaveKind.Single)
                    {
                        var f = (float)d;
                        if (!float.IsFinite(f))
                        {
                            return OutOfRange;
                        }
                        value = MsgValue.FromSingle(f);
                    }
                    else
                    {
                        if (!double.IsFinite(d))
                        {
                            return OutOfRange;
                        }
                        value = MsgValue.FromDouble(d);
                    }
                    return null;
                }
                case SaveKind.Bool:
                    if (!bool.TryParse(t, out var b))
                    {
                        return NotBool;
                    }
                    value = MsgValue.FromBool(b);
                    return null;
                case SaveKind.String:
                    value = MsgValue.FromString(text ?? "");
                    return null;
                default:
                    return NotEditable;
            }
        }
    }
}
