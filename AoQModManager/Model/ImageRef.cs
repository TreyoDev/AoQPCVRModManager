// AoQ Mod Manager v2: image references (WP1 model; loading/LRU is UI/Images.cs, WP3).
// Sources: file (absolute, or relative to BaseDir = the calling mod's DLL folder), embedded resource of an assembly,
// a Texture2D or Sprite owned by a mod (never destroyed by the manager), or (registry only) an https URL.
using System.Reflection;
using UnityEngine;

namespace AoQModManager.Model
{
    internal enum ImageSource { None, File, Resource, Texture, Sprite, Url }

    internal sealed class ImageRef
    {
        internal ImageSource Source;
        internal string Path;          // File: as given (absolute or relative)
        internal string BaseDir;       // File: folder of the owning mod's DLL (relative paths resolve against it)
        internal string ResourceName;  // Resource
        internal Assembly Assembly;    // Resource
        internal Texture2D Texture;    // Texture (mod-owned)
        internal Sprite Sprite;        // Sprite (mod-owned)
        internal string Url;           // Url (https, cached under BepInEx/AoQModManager/cache/img/)

        internal static ImageRef File(string path, string baseDir = null) => new ImageRef { Source = ImageSource.File, Path = path, BaseDir = baseDir };
        internal static ImageRef Resource(string name, Assembly asm) => new ImageRef { Source = ImageSource.Resource, ResourceName = name, Assembly = asm };
        internal static ImageRef FromTexture(Texture2D t) => new ImageRef { Source = ImageSource.Texture, Texture = t };
        internal static ImageRef FromSprite(Sprite s) => new ImageRef { Source = ImageSource.Sprite, Sprite = s };
        internal static ImageRef FromUrl(string url) => new ImageRef { Source = ImageSource.Url, Url = url };

        /// File path with BaseDir applied (null for non-file sources).
        internal string ResolvedPath
        {
            get
            {
                if (Source != ImageSource.File || string.IsNullOrEmpty(Path)) return null;
                if (System.IO.Path.IsPathRooted(Path) || string.IsNullOrEmpty(BaseDir)) return Path;
                return System.IO.Path.Combine(BaseDir, Path);
            }
        }

        /// The manager may destroy what it decoded itself (file/resource/url), never textures/sprites owned by mods.
        internal bool OwnedByManager => Source == ImageSource.File || Source == ImageSource.Resource || Source == ImageSource.Url;

        /// Cache key for the image loader's LRU (null for mod-owned objects, which are never cached).
        internal string CacheKey
        {
            get
            {
                switch (Source)
                {
                    case ImageSource.File: return "file:" + ResolvedPath;
                    case ImageSource.Resource: return "res:" + (Assembly != null ? Assembly.FullName : "?") + ":" + ResourceName;
                    case ImageSource.Url: return "url:" + Url;
                    default: return null;
                }
            }
        }

        public override string ToString()
        {
            switch (Source)
            {
                case ImageSource.File: return "file " + ResolvedPath;
                case ImageSource.Resource: return "resource " + ResourceName;
                case ImageSource.Texture: return "texture " + (Texture != null ? Texture.name : "(destroyed)");
                case ImageSource.Sprite: return "sprite " + (Sprite != null ? Sprite.name : "(destroyed)");
                case ImageSource.Url: return "url " + Url;
                default: return "none";
            }
        }
    }
}
