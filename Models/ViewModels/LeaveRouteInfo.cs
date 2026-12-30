namespace Take_Leave.Models.ViewModels
{
    /// <summary>One department the applicant can send a leave application to.</summary>
    public class LeaveRouteDepartment
    {
        public int Id { get; set; }
        public string Name { get; set; } = string.Empty;
        public string? HeadName { get; set; }
    }

    /// <summary>
    /// Everything the "Send application to" section of the Apply Leave form needs:
    /// the departments (with their current head) and the admins who always get a copy.
    /// </summary>
    public class LeaveRouteInfo
    {
        public int? OwnDepartmentId { get; set; }
        public int? SelectedDepartmentId { get; set; }
        public List<LeaveRouteDepartment> Departments { get; set; } = new();
        public List<string> AdminNames { get; set; } = new();
    }
}
