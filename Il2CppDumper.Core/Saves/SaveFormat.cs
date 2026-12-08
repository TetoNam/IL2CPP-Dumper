using System;
using System.IO;
using System.Linq;
using Il2CppDumper.Browse;
using Il2CppDumper.Game;

namespace Il2CppDumper.Saves
{
    /// <summary>
    /// The save layout the editor understands: MessagePack ([MessagePackObject] with [Key(n)] arrays) → zlib →
    /// optionally AES-CBC (PKCS7) with a PBKDF2-SHA1 key. Which files, which classes and which key come from the
    /// game's <see cref="GameProfile"/>.
    /// </summary>
    public static class SaveFormat
    {
        public const string NoProfile = "이 게임의 세이브 정보가 없습니다(Il2CppDumper_mods\\game-profile.json)";
        public const string NotSupported = "이 게임의 세이브 형식은 지원하지 않습니다";

        /// <summary>Null when the profile fits the opened game, else a Korean reason.</summary>
        public static string Check(GameModel model, GameLocation game, SaveProfile profile)
        {
            if (profile == null)
            {
                return NoProfile;
            }
            bool Root(string name) => model.Types.Any(t => FullName(t) == name
                && t.Attributes.Any(a => a.StartsWith("[MessagePackObject", StringComparison.Ordinal)));
            var fits = profile.Files.Count > 0 && profile.Files.All(f => Root(f.RootType))
                && Directory.Exists(Path.Combine(game.Root, profile.Folder));
            return fits ? null : NotSupported;
        }

        private static string FullName(TypeNode t) => t.Namespace.Length > 0 ? $"{t.Namespace}.{t.Name}" : t.Name;
    }
}
