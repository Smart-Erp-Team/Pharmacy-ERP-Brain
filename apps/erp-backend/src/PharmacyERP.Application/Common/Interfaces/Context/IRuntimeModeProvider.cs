namespace PharmacyERP.Application.Common.Interfaces.Context
{
    public interface IRuntimeModeProvider
    {
        ErpRuntimeMode CurrentMode { get; }
        Guid? EnrolledBranchId { get; }

        /// <summary>
        /// Optional organization identifier known for an enrolled <c>BranchLocal</c> node
        /// (from static <c>Sync:OrganizationId</c> configuration or dynamic <see cref="IBranchNodeStateStore"/>).
        /// </summary>
        Guid? EnrolledOrganizationId => null;

        /// <summary>
        /// Indicates whether this node is ready for operational requests: always <see langword="true"/> on
        /// <c>Cloud</c>, and <see langword="true"/> on <c>BranchLocal</c> once <see cref="EnrolledBranchId"/> is populated.
        /// </summary>
        bool IsEnrolled => CurrentMode == ErpRuntimeMode.Cloud
            || (EnrolledBranchId.HasValue && EnrolledBranchId.Value != Guid.Empty);

        /// <summary>
        /// Refreshes dynamically enrolled branch state in memory after activation or reset without process restart.
        /// </summary>
        void RefreshFromStore() { }
    }
}
