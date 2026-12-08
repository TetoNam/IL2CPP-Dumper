using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace Il2CppDumper.Saves
{
    /// <summary>
    /// One value in a save as the editor shows it: a top-level field (by [Key(n)]), or an element of a collection.
    /// A dictionary entry is one item whose <see cref="Node"/> is the value and <see cref="KeyNode"/> the key.
    /// </summary>
    public sealed class SaveItem
    {
        private readonly SaveDocument doc;
        private List<SaveItem> children;

        internal SaveItem(SaveDocument doc, int key, string label, SaveType type, MsgValue node, SaveItem parent, MsgValue keyNode, string readOnly)
        {
            this.doc = doc;
            Key = key;
            Label = label;
            Type = type;
            Node = node;
            Parent = parent;
            KeyNode = keyNode;
            ReadOnly = readOnly;
        }

        /// <summary>The [Key(n)] number for fields, the position for collection elements.</summary>
        public int Key { get; }
        public string Label { get; }
        public SaveType Type { get; }

        /// <summary>Null for a field the save does not contain yet.</summary>
        public MsgValue Node { get; }
        public SaveItem Parent { get; }
        public MsgValue KeyNode { get; }

        /// <summary>Why this item cannot be edited (Korean), or null.</summary>
        public string ReadOnly { get; }

        /// <summary>The type without Nullable.</summary>
        public SaveType Value => Type.Kind == SaveKind.Nullable ? Type.Args[0] : Type;

        public bool CanEdit => ReadOnly == null && Value.Kind is SaveKind.Integer or SaveKind.Enum or SaveKind.Double or SaveKind.Single or SaveKind.Bool or SaveKind.String;
        public bool CanClear => ReadOnly == null && Type.Kind == SaveKind.Nullable && Node.Kind != MsgKind.Nil;
        public bool CanAdd => ReadOnly == null && Value.Kind is SaveKind.Set or SaveKind.List or SaveKind.Dictionary;
        public bool CanRemove => Parent is { ReadOnly: null } p && p.Value.Kind is SaveKind.Set or SaveKind.List or SaveKind.Dictionary;
        public bool IsChanged => Node != null && Node.IsDirty();

        /// <summary>Enum member names for picking a value or a new element/key; null otherwise.</summary>
        public IReadOnlyList<string> Choices => Value.Kind == SaveKind.Enum ? Value.Enum.Members.Select(m => m.Name).ToList() : null;

        public string ValueText => Node == null ? "" : SaveDocument.Text(Type, Node);

        public IReadOnlyList<SaveItem> Children => children ??= doc.ChildrenOf(this);

        internal void Invalidate() => children = null;
    }

    /// <summary>A decoded save: typed items over a MessagePack tree, edits, and encoding with unchanged bytes kept.</summary>
    public sealed class SaveDocument
    {
        public const string Mismatch = "형식이 맞지 않아 고칠 수 없습니다";
        public const string Absent = "이 세이브에는 아직 없는 항목입니다(게임에서 한 번 저장하면 생깁니다)";
        public const string Unnamed = "이름이 없는 항목이라 고칠 수 없습니다";
        public const string ViewOnly = "이 항목은 보기만 할 수 있습니다";
        public const string Duplicate = "이미 있는 항목입니다";
        public const string CannotClear = "비울 수 없는 항목입니다";
        public const string CannotAdd = "이 형식의 항목은 추가할 수 없습니다";

        private readonly byte[] original;
        private readonly SaveSchema schema;
        private MsgValue root;
        private List<SaveItem> items;
        private Dictionary<int, SaveItem> byKey;

        private SaveDocument(byte[] original, SaveSchema schema)
        {
            this.original = original;
            this.schema = schema;
            Build();
        }

        public static SaveDocument Load(byte[] msgPack, SaveSchema schema) => new(msgPack, schema);

        public IReadOnlyList<SaveItem> Items => items;

        public SaveItem Field(int key) => byKey[key];

        public int ChangedCount => items.Count(i => i.IsChanged);

        public byte[] Encode() => MsgPackWriter.Write(root, original);

        public void Discard() => Build();

        private void Build()
        {
            root = MsgPackReader.Read(original);
            if (root.Kind != MsgKind.Array)
            {
                throw new SaveFormatException("세이브의 최상위가 배열이 아닙니다");
            }
            items = [];
            foreach (var key in schema.Fields.Keys.Union(Enumerable.Range(0, root.Items.Count).Where(i => root.Items[i].Kind != MsgKind.Nil)).Order())
            {
                SaveItem item;
                if (schema.Fields.TryGetValue(key, out var f))
                {
                    var label = $"{key}  {f.Name}";
                    item = key < root.Items.Count
                        ? new SaveItem(this, key, label, f.Type, root.Items[key], null, null, ReadOnlyReason(f.Type, root.Items[key]))
                        : new SaveItem(this, key, label, f.Type, null, null, null, Absent);
                }
                else
                {
                    item = new SaveItem(this, key, $"{key}  (이름 없음 #{key})", SaveType.Simple(SaveKind.Unsupported, "?"), root.Items[key], null, null, Unnamed);
                }
                items.Add(item);
            }
            byKey = items.ToDictionary(i => i.Key);
        }

        // ---------------------------------------------------------------- edits

        /// <returns>Null on success, else why it was refused (nothing changes).</returns>
        public string SetValue(SaveItem item, string text)
        {
            if (!item.CanEdit)
            {
                return item.ReadOnly ?? SaveValues.NotEditable;
            }
            var error = SaveValues.Parse(item.Value, text, out var value);
            if (error != null)
            {
                return error;
            }
            item.Node.ReplaceWith(value);
            return null;
        }

        public string SetNull(SaveItem item)
        {
            if (item.ReadOnly != null || item.Type.Kind != SaveKind.Nullable)
            {
                return item.ReadOnly ?? CannotClear;
            }
            if (item.Node.Kind != MsgKind.Nil)
            {
                item.Node.ReplaceWith(MsgValue.Nil());
                item.Invalidate();
            }
            return null;
        }

        /// <param name="text">The new element (sets, lists) or the new key (dictionaries; its value starts at the type's default).</param>
        public string Add(SaveItem collection, string text)
        {
            if (!collection.CanAdd)
            {
                return collection.ReadOnly ?? CannotAdd;
            }
            var kind = collection.Value.Kind;
            var elementType = collection.Value.Args[0];
            var error = SaveValues.Parse(elementType, text, out var value);
            if (error != null)
            {
                return error;
            }
            MsgValue fill = null;
            if (kind == SaveKind.Dictionary && (fill = Default(collection.Value.Args[1])) == null)
            {
                return CannotAdd;
            }
            var node = collection.Node;
            if (node.Kind == MsgKind.Nil)
            {
                node.ReplaceWith(kind == SaveKind.Dictionary ? MsgValue.NewMap() : MsgValue.NewArray());
            }
            var existing = kind == SaveKind.Dictionary ? node.Items.Where((_, i) => i % 2 == 0) : node.Items;
            if (kind != SaveKind.List && existing.Any(x => Same(x, value)))
            {
                return Duplicate;
            }
            node.Items.Add(value);
            if (fill != null)
            {
                node.Items.Add(fill);
            }
            node.MarkChanged();
            collection.Invalidate();
            return null;
        }

        public void Remove(SaveItem element)
        {
            if (!element.CanRemove)
            {
                return;
            }
            var container = element.Parent.Node;
            if (element.KeyNode != null)
            {
                var at = container.Items.IndexOf(element.KeyNode);
                container.Items.RemoveRange(at, 2);
            }
            else
            {
                container.Items.Remove(element.Node);
            }
            container.MarkChanged();
            element.Parent.Invalidate();
        }

        // ---------------------------------------------------------------- structure

        internal List<SaveItem> ChildrenOf(SaveItem item)
        {
            var list = new List<SaveItem>();
            if (item.Node == null || item.Node.Kind == MsgKind.Nil || item.ReadOnly != null)
            {
                return list;
            }
            var t = item.Value;
            var nodes = item.Node.Items;
            switch (t.Kind)
            {
                case SaveKind.Set:
                case SaveKind.List:
                    for (var i = 0; i < nodes.Count; i++)
                    {
                        list.Add(new SaveItem(this, i, Text(t.Args[0], nodes[i]), t.Args[0], nodes[i], item, null, ReadOnlyReason(t.Args[0], nodes[i])));
                    }
                    break;
                case SaveKind.Dictionary:
                    for (var i = 0; i + 1 < nodes.Count; i += 2)
                    {
                        var reason = Matches(t.Args[0], nodes[i]) ? ReadOnlyReason(t.Args[1], nodes[i + 1]) : Mismatch;
                        list.Add(new SaveItem(this, i / 2, Text(t.Args[0], nodes[i]), t.Args[1], nodes[i + 1], item, nodes[i], reason));
                    }
                    break;
                case SaveKind.Tuple:
                    for (var i = 0; i < nodes.Count; i++)
                    {
                        list.Add(new SaveItem(this, i, $"Item{i + 1}", t.Args[i], nodes[i], item, null, ReadOnlyReason(t.Args[i], nodes[i])));
                    }
                    break;
            }
            return list;
        }

        private static string ReadOnlyReason(SaveType type, MsgValue node)
        {
            if (!Matches(type, node))
            {
                return Mismatch;
            }
            var t = type.Kind == SaveKind.Nullable ? type.Args[0] : type;
            return t.Kind switch
            {
                SaveKind.Unsupported => t.Unsupported,
                SaveKind.Bytes => ViewOnly,
                _ => null,
            };
        }

        private static bool Matches(SaveType type, MsgValue node) => type.Kind switch
        {
            SaveKind.Nullable => node.Kind == MsgKind.Nil || Matches(type.Args[0], node),
            SaveKind.Integer or SaveKind.Enum => node.Kind == MsgKind.Int,
            SaveKind.Double => node.Kind == MsgKind.Float64,
            SaveKind.Single => node.Kind == MsgKind.Float32,
            SaveKind.Bool => node.Kind == MsgKind.Bool,
            SaveKind.String => node.Kind is MsgKind.Str or MsgKind.Nil,
            SaveKind.Bytes => node.Kind is MsgKind.Bin or MsgKind.Nil,
            SaveKind.Dictionary => node.Kind is MsgKind.Map or MsgKind.Nil,
            SaveKind.Set or SaveKind.List => node.Kind is MsgKind.Array or MsgKind.Nil,
            SaveKind.Tuple => node.Kind == MsgKind.Array && node.Items.Count == type.Args.Count,
            _ => true,
        };

        private static MsgValue Default(SaveType type) => type.Kind switch
        {
            SaveKind.Integer or SaveKind.Enum => MsgValue.FromInt(0),
            SaveKind.Double => MsgValue.FromDouble(0),
            SaveKind.Single => MsgValue.FromSingle(0),
            SaveKind.Bool => MsgValue.FromBool(false),
            SaveKind.String => MsgValue.FromString(""),
            SaveKind.Nullable => MsgValue.Nil(),
            SaveKind.Dictionary => MsgValue.NewMap(),
            SaveKind.Set or SaveKind.List => MsgValue.NewArray(),
            SaveKind.Tuple => TupleOfDefaults(type),
            _ => null,
        };

        private static MsgValue TupleOfDefaults(SaveType type)
        {
            var tuple = MsgValue.NewArray();
            foreach (var arg in type.Args)
            {
                if (Default(arg) is not { } d)
                {
                    return null;
                }
                tuple.Items.Add(d);
            }
            return tuple;
        }

        private static bool Same(MsgValue a, MsgValue b) => a.Kind == b.Kind && a.Kind switch
        {
            MsgKind.Int => a.Int == b.Int,
            MsgKind.Float32 or MsgKind.Float64 => a.Float.Equals(b.Float),
            MsgKind.Str => a.Str == b.Str,
            MsgKind.Bool => a.Bool == b.Bool,
            MsgKind.Nil => true,
            _ => false,
        };

        /// <summary>How a value reads in the editor: enum values with their name, collections as a count.</summary>
        internal static string Text(SaveType type, MsgValue node)
        {
            var t = type.Kind == SaveKind.Nullable ? type.Args[0] : type;
            var c = CultureInfo.InvariantCulture;
            switch (node.Kind)
            {
                case MsgKind.Nil:
                    return "(없음)";
                case MsgKind.Int:
                    if (t.Kind == SaveKind.Enum && t.Enum.Members.FirstOrDefault(m => m.Value == node.Int) is { Name: { } name })
                    {
                        return $"{name} ({node.Int.ToString(c)})";
                    }
                    return node.Int.ToString(c);
                case MsgKind.Float32:
                    return ((float)node.Float).ToString("R", c);
                case MsgKind.Float64:
                    return node.Float.ToString("R", c);
                case MsgKind.Bool:
                    return node.Bool ? "true" : "false";
                case MsgKind.Str:
                    return node.Str;
                case MsgKind.Bin:
                    return $"{node.Bin.Length}바이트";
                case MsgKind.Array when t.Kind == SaveKind.Tuple && node.Items.Count == t.Args.Count:
                    return "(" + string.Join(", ", node.Items.Select((x, i) => Text(t.Args[i], x))) + ")";
                case MsgKind.Array:
                    return $"{node.Items.Count}개";
                case MsgKind.Map:
                    return $"{node.Items.Count / 2}개";
                default:
                    return "(확장 값)";
            }
        }
    }
}
