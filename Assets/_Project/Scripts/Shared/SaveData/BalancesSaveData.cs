using System;

namespace Spiro.Shared
{
    [Serializable]
    public class BalancesSaveData : SaveData
    {
        public override string FileName => "balances.sav";

        public long token;
        public long starCore;
        public long zenPoint;

        // True when a push_balance failed and these balances are still unsynced. Persisted (rather
        // than kept only in BalancesManager._hasPendingPush) so the retry survives the app being
        // killed — on the next launch the flag is reloaded and the push is retried after login.
        public bool hasPendingPush;
    }
}
