using UnityEngine;


namespace Modules.General.Utilities
{
    public class SplashHelperDummy : ISplashHelper
    {
        public Vector2 SplashSize => Vector2.zero;
        public Texture2D LoadSplash() => null;
        public void UnloadSplash(Texture2D texture) { }
    }
}