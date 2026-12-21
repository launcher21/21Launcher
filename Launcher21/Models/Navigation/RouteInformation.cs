namespace Launcher21
{
    public enum RouteStatus { Normal, OnSite, Error }

    public class RouteInformation
    {
        public string Title { get; set; } = "";
        public int IconId { get; set; }
        public string Distance { get; set; } = "";
        public string Duration { get; set; } = "";
        public bool DurationBetter { get; set; } = false;
        public bool DurationWorse { get; set; } = false;
        public bool Valid { get; set; } = true;
        public RouteStatus Status { get; set; } = RouteStatus.Error;
    }
}
