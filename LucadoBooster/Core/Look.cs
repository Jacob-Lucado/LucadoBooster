namespace LucadoBooster.Core
{
    /// <summary>A theme: its colors, its letters and what the top of the Pit board looks like.</summary>
    public sealed class Look
    {
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public string Blurb { get; set; } = "";
        public string Bg { get; set; } = "#17131A";
        public string Panel { get; set; } = "#211B25";
        /// <summary>Empty picks a light or dark one that can be read.</summary>
        public string Text { get; set; } = "";
        public string Muted { get; set; } = "";
        public string Accent { get; set; } = "#FFB02E";
        /// <summary>The other end of the main buttons' color. Empty is the accent alone.</summary>
        public string Accent2 { get; set; } = "";
        /// <summary>pit, track, dials, timing, poster or plain.</summary>
        public string Top { get; set; } = "pit";
        public string Driver { get; set; } = "kart";
        /// <summary>The place behind the driver: one that comes with the app, or a picture on this PC.</summary>
        public string Track { get; set; } = "sky";
        public string Big { get; set; } = "Pit";
        public string Font { get; set; } = "";
        public Look Copy() => (Look)MemberwiseClone();
    }
}
