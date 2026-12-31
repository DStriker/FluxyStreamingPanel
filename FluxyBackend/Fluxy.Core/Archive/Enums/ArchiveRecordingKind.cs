namespace Fluxy.Core.Archive.Enums
{
    /// <summary>
    /// The splitting rule one archive recording file was written under.
    /// </summary>
    public enum ArchiveRecordingKind
    {
        /// <summary>The file holds one programme from the stream's exact guide pair.</summary>
        EpgProgramme = 1,

        /// <summary>The file holds one installation-timezone wall-clock hour.</summary>
        Hourly = 2
    }
}
