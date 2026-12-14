namespace Unity.Services.PushNotifications.Cli
{
    /// <summary>
    /// The constants this package's CLI commands use: their group and tags, so each has one source of truth.
    /// Keep one class per package: a const read from another assembly is compiled into the reader, so a
    /// shared class would go stale in every package not rebuilt with it.
    /// Each command carries both the cascading <see cref="Service"/> path and the flat
    /// <see cref="PushNotifications"/>: the segment-aware <c>--tag</c> filter reaches a command through
    /// <c>services</c> / <c>services/pushnotifications</c> via the path, but only through <c>pushnotifications</c>
    /// via the flat tag.
    /// </summary>
    static class PushNotificationsCliConstants
    {
        public const string Group = "services.pushnotifications";
        public const string Service = "services/pushnotifications";
        public const string PushNotifications = "pushnotifications";
    }
}
