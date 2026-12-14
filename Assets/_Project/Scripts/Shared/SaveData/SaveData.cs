namespace Spiro.Shared
{
    /// <summary>
    /// Base type for every per-category save class. Each subclass's fields ARE the set of
    /// values valid for that category — no separate key strings.
    /// </summary>
    public abstract class SaveData
    {
        /// <summary>Name of the encrypted file this category is stored in, under Application.persistentDataPath/save/.</summary>
        public abstract string FileName { get; }

        /// <summary>
        /// True for categories that must survive <see cref="SaveManager.DeleteAll"/> (logout, kick,
        /// "Clear All Local Data" cheat). Defaults to false — only override for state that is
        /// intentionally independent of the current login session, e.g. <see cref="TesterSaveData"/>'s
        /// Tester Mode flag, which must keep running across a logout/re-login.
        /// </summary>
        public virtual bool PersistThroughLogout => false;
    }
}
