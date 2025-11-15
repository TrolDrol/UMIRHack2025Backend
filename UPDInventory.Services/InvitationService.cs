using Microsoft.EntityFrameworkCore;
using UPDInventory.Core.Entities;
using UPDInventory.Core.Interfaces;
using UPDInventory.Core.Data;

namespace UPDInventory.Services
{
    public class InvitationService : IInvitationService
    {
        private readonly AppDbContext _context;

        public InvitationService(AppDbContext context)
        {
            _context = context;
        }

        public async Task<string> GenerateInvitationTokenAsync(int organizationId)
        {
            // Генерируем токен из названия организации + timestamp + random
            var organization = await _context.Organizations.FindAsync(organizationId);
            if (organization == null)
                throw new ArgumentException("Организация не найдена");

            var timestamp = DateTime.UtcNow.Ticks;
            var random = new Random().Next(1000, 9999);
            var token = $"{organization.Name.Replace(" ", "")}-{timestamp}-{random}";
            
            // Очищаем от спецсимволов
            token = new string(token.Where(c => char.IsLetterOrDigit(c) || c == '-').ToArray());

            var invitation = new OrganizationInvitation
            {
                OrganizationId = organizationId,
                Token = token,
                CreatedAt = DateTime.UtcNow,
                ExpiresAt = DateTime.UtcNow.AddDays(7), // Токен действует 7 дней
                IsUsed = false
            };

            _context.OrganizationInvitations.Add(invitation);
            await _context.SaveChangesAsync();

            return token;
        }

        public async Task<bool> ValidateInvitationTokenAsync(string token, int organizationId)
        {
            var invitation = await _context.OrganizationInvitations
                .FirstOrDefaultAsync(i => i.Token == token && 
                                         i.OrganizationId == organizationId &&
                                         !i.IsUsed &&
                                         i.ExpiresAt > DateTime.UtcNow);

            return invitation != null;
        }

        public async Task<bool> UseInvitationTokenAsync(string token, int userId)
        {
            var invitation = await _context.OrganizationInvitations
                .FirstOrDefaultAsync(i => i.Token == token && !i.IsUsed && i.ExpiresAt > DateTime.UtcNow);

            if (invitation == null)
                return false;

            // Проверяем, не состоит ли пользователь уже в организации
            var existingMembership = await _context.UserOrganizations
                .FirstOrDefaultAsync(uo => uo.UserId == userId && uo.OrganizationId == invitation.OrganizationId);

            if (existingMembership != null)
                return false; // Уже состоит в организации

            // Добавляем пользователя в организацию с ролью auditor (проверяющий)
            var userOrganization = new UserOrganization
            {
                UserId = userId,
                OrganizationId = invitation.OrganizationId,
                Role = "auditor",
                CreatedAt = DateTime.UtcNow
            };

            _context.UserOrganizations.Add(userOrganization);

            // Помечаем приглашение как использованное
            invitation.IsUsed = true;
            invitation.UsedByUserId = userId;
            invitation.UsedAt = DateTime.UtcNow;

            await _context.SaveChangesAsync();
            return true;
        }

        public async Task<OrganizationInvitation?> GetInvitationByTokenAsync(string token)
        {
            return await _context.OrganizationInvitations
                .Include(i => i.Organization)
                .FirstOrDefaultAsync(i => i.Token == token);
        }
    }
}