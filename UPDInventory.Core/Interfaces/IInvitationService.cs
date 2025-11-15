using UPDInventory.Core.Entities;

namespace UPDInventory.Core.Interfaces
{
    public interface IInvitationService
    {
        Task<string> GenerateInvitationTokenAsync(int organizationId);
        Task<bool> ValidateInvitationTokenAsync(string token, int organizationId);
        Task<bool> UseInvitationTokenAsync(string token, int userId);
        Task<OrganizationInvitation?> GetInvitationByTokenAsync(string token);
    }
}