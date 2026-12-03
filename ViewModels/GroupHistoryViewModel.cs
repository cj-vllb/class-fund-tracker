namespace ClassFundTracker.ViewModels
{
    public class GroupHistoryItemViewModel
    {
        public string GroupName { get; set; } = string.Empty;
        public string UserName { get; set; } = string.Empty;
        public string Action { get; set; } = string.Empty;
        public string Details { get; set; } = string.Empty;
        public DateTime CreatedAt { get; set; }
    }

    public class GroupHistoryViewModel
    {
        public List<GroupHistoryItemViewModel> Items { get; set; } = new List<GroupHistoryItemViewModel>();
    }
}
