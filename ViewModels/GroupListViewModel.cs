namespace ClassFundTracker.ViewModels
{
    // Used by Index (My Group), Archived and Trash.
    public class GroupListViewModel
    {
        // "Index", "Archived" or "Trash". Also the action name used to return to the page.
        public string Mode { get; set; } = "Index";

        public string PageTitle { get; set; } = "My Group";

        public string? Search { get; set; }

        public List<GroupCardViewModel> Groups { get; set; } = new List<GroupCardViewModel>();

        public string EmptyTitle { get; set; } = string.Empty;
        public string EmptyMessage { get; set; } = string.Empty;
    }
}
