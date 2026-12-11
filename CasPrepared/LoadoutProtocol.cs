namespace CasPrepared
{
    internal static class LoadoutProtocol
    {
        // client -> host request channels (CUCoreLib MultiplayerApi envelope).
        // The protocol version is part of the channel name: CUCoreLib ignores requests on unknown channels,
        // so a host and a client on different protocol versions see each other as "no mod" (no answer).
        // Bump it whenever host and client must agree (1.1: item rules change what a purchase may contain;
        // 1.2: "hide everything" rules, repeat purchases every N layers).
        public const string Version = "v3";
        public const string StatusChannel = "casprepared." + Version + ".status";
        public const string BuyChannel = "casprepared." + Version + ".buy";
        public const string GiveChannel = "casprepared." + Version + ".give"; // cheat: grant another loadout window

        // status values
        public const string StateWaiting = "waiting";     // body not spawned yet / not tracked yet
        public const string StateAvailable = "available"; // menu may be used
        public const string StateUsed = "used";           // loadout already taken this campaign
        public const string StateExpired = "expired";     // window time ran out / moved too far / left
        public const string StateDisabled = "disabled";   // host turned the mod off

        // payload keys
        public const string KeyState = "state";
        public const string KeyBudget = "budget";
        public const string KeyMultiplier = "mult";
        public const string KeyRemaining = "remaining";
        public const string KeyDistance = "distance";
        public const string KeyMaxDistance = "maxDistance";
        public const string KeyReason = "reason";
        public const string KeyItems = "items";
        public const string KeyReady = "ready"; // client: loading screen gone, body settled
        public const string KeyOk = "ok";
        public const string KeyError = "error";
        public const string KeyStatus = "status";
        public const string KeyTarget = "target";
        public const string KeyMessage = "message";
        // item rules sync (1.1): the client sends the hash it has, the host sends the rules when it differs
        public const string KeyRulesHash = "rulesHash";
        public const string KeyRules = "rules";
        // Starter Kits interop (1.2): host's rule, mirrored by Interop.LoadoutInterop on clients
        public const string KeyProvider = "provider";
        public const string KeySkPhysical = "skPhysical";
        // 1.2: layers. "repeat" = this window is a repeat purchase (every N layers, own budget),
        // "layer" / "nextLayer" are shown to players as 1-based layer numbers.
        public const string KeyRepeat = "repeat";
        public const string KeyLayer = "layer";
        public const string KeyNextLayer = "nextLayer";
        // reason value: the loadout was a random Quickstart crate
        public const string ReasonQuickstart = "quickstart";
        // 1.3 (optional, older peers ignore it): the character's subject number for the delivery line,
        // and in the buy answer whether the crate comes by teleport (the client then skips its own alert)
        public const string KeySpecimen = "specimen";
        public const string KeyDelivery = "delivery";
        // 1.4 (optional): amount limits, sent only while another mod's run rules are in force
        public const string KeyMaxPerItem = "maxPerItem";
        public const string KeyMaxTotalItems = "maxTotalItems";
    }
}
