using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using UPDInventory.Core.Entities;
using UPDInventory.Core.DTOs;
using UPDInventory.Services.Interfaces;
using UPDInventory.Core.Interfaces;
using UPDInventory.Core.Data;
using System.Security.Claims;
using UPDInventory.Services;

namespace UPDInventory.API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class AuthController : ControllerBase
    {
        private readonly ITokenService _tokenService;
        private readonly AppDbContext _context;
        private readonly IInvitationService _invitationService;

        public AuthController(ITokenService tokenService, AppDbContext context)
        {
            _tokenService = tokenService;
            _context = context;
        }

        [HttpPost("login")]
        public async Task<ActionResult<AuthResponse>> Login(LoginRequest request)
        {
            // Поиск пользователя по email
            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.Email == request.Email);

            if (user == null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            {
                return Unauthorized(new  
                {  
                    Message = "Неверный email или пароль" 
                });
            }

            // Получение организаций пользователя
            var organizations = await _context.UserOrganizations
                .Where(uo => uo.UserId == user.Id)
                .Include(uo => uo.Organization)
                .Select(uo => new OrganizationRole
                {
                    OrganizationId = uo.Organization.Id,
                    OrganizationName = uo.Organization.Name,
                    Role = uo.Role
                })
                .ToListAsync();

            var token = _tokenService.GenerateToken(user, organizations);

            return Ok(new 
            {
                Token = token,
                User = new UserInfo
                {
                    Id = user.Id,
                    Email = user.Email,
                    FullName = user.FullName
                }
            });
        }

        [HttpPost("login/mobile")]
        public async Task<ActionResult<AuthResponse>> MobileLogin(LoginRequest request)
        {
            // Поиск пользователя по email
            var user = await _context.Users
                .FirstOrDefaultAsync(u => u.Email == request.Email);

            if (user == null || !BCrypt.Net.BCrypt.Verify(request.Password, user.PasswordHash))
            {
                return Unauthorized(new  
                {  
                    Message = "Неверный email или пароль" 
                });
            }

            var token = _tokenService.GenerateToken(user, new List<OrganizationRole>());
            var authResponse = new AuthResponse
            {
                Token = token,
                ExpiresAt = DateTime.UtcNow.AddDays(7), // или из настроек токена
                User = new UserInfo
                {
                    Id = user.Id,
                    Email = user.Email,
                    FullName = user.FullName,
                    Organizations = new List<OrganizationRole>()
                }
            };

            return Ok(ApiResponse<AuthResponse>.SuccessResponse(authResponse));
        }

        [HttpPost("register")]
        public async Task<ActionResult<AuthResponse>> Register(AuthRequest request)
        {
            // Проверка существования пользователя
            if (await _context.Users.AnyAsync(u => u.Email == request.Email))
            {
                return BadRequest(new  
                {  
                    Message = "Пользователь с таким email уже существует" 
                });
            }

            // Создание нового пользователя
            var user = new User
            {
                Email = request.Email,
                FullName = request.Name,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
                CreatedAt = DateTime.UtcNow
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            // Генерация токена (без организаций для нового пользователя)
            var token = _tokenService.GenerateToken(user, new List<OrganizationRole>());

            return Ok(new 
            {
                Message = "Регистрация успешна",
                Token = token,
                User = new UserInfo
                {
                    Id = user.Id,
                    Email = user.Email,
                    FullName = user.FullName
                }
            });
        }

        [HttpPost("register/mobile")]
        public async Task<ActionResult<AuthResponse>> MobileRegister(AuthRequest request)
        {
            // Проверка существования пользователя
            if (await _context.Users.AnyAsync(u => u.Email == request.Email))
            {
                return BadRequest(new  
                {  
                    Message = "Пользователь с таким email уже существует" 
                });
            }

            // Создание нового пользователя
            var user = new User
            {
                Email = request.Email,
                FullName = request.Name,
                PasswordHash = BCrypt.Net.BCrypt.HashPassword(request.Password),
                CreatedAt = DateTime.UtcNow
            };

            _context.Users.Add(user);
            await _context.SaveChangesAsync();

            // Генерация токена (без организаций для нового пользователя)
            var token = _tokenService.GenerateToken(user, new List<OrganizationRole>());

            return Ok(new 
            {
                Message = "Регистрация успешна",
                Token = token,
                User = new UserInfo
                {
                    Id = user.Id,
                    Email = user.Email,
                    FullName = user.FullName
                }
            });
        }

        [HttpGet("invitation/{organizationId}")]
        [Authorize]
        public async Task<ActionResult<ApiResponse>> GenerateInvitation(int organizationId)
        {
            try
            {
                var userId = GetUserIdFromClaims();
                if (!userId.HasValue)
                    return Unauthorized(ApiResponse.ErrorResponse("Неавторизованный доступ"));

                // Проверяем, что пользователь является администратором организации
                var userOrg = await _context.UserOrganizations
                    .FirstOrDefaultAsync(uo => uo.UserId == userId.Value && 
                                            uo.OrganizationId == organizationId && 
                                            uo.Role == "admin");

                if (userOrg == null)
                    return Ok(ApiResponse.ErrorResponse("Недостаточно прав", "Только администратор может создавать приглашения"));

                var invitationService = new InvitationService(_context);
                var token = await invitationService.GenerateInvitationTokenAsync(organizationId);

                return Ok(ApiResponse<string>.SuccessResponse(token, "Токен приглашения создан"));
            }
            catch (Exception ex)
            {
                return BadRequest(ApiResponse.ErrorResponse("Ошибка создания приглашения", ex.Message));
            }
        }

        [HttpPost("invitation/join")]
        [Authorize]
        public async Task<ActionResult<ApiResponse>> JoinOrganization([FromBody] JoinOrganizationRequest request)
        {
            try
            {
                var userId = GetUserIdFromClaims();
                if (!userId.HasValue)
                    return Unauthorized(ApiResponse.ErrorResponse("Неавторизованный доступ"));

                var invitationService = new InvitationService(_context);
                
                // Проверяем валидность токена
                if (!await invitationService.ValidateInvitationTokenAsync(request.Token, request.OrganizationId))
                {
                    return BadRequest(ApiResponse.ErrorResponse("Недействительное приглашение", "Токен недействителен или просрочен"));
                }

                // Используем токен для добавления пользователя в организацию
                var success = await invitationService.UseInvitationTokenAsync(request.Token, userId.Value);

                if (success)
                {
                    return Ok(ApiResponse.SuccessResponse("Вы успешно присоединились к организации"));
                }
                else
                {
                    return BadRequest(ApiResponse.ErrorResponse("Не удалось присоединиться", "Возможно, вы уже состоите в этой организации"));
                }
            }
            catch (Exception ex)
            {
                return BadRequest(ApiResponse.ErrorResponse("Ошибка присоединения", ex.Message));
            }
        }

        private int? GetUserIdFromClaims()
        {
            var userIdClaim = User.FindFirst("userId") ?? User.FindFirst(ClaimTypes.NameIdentifier);
            if (userIdClaim != null && int.TryParse(userIdClaim.Value, out int userId))
            {
                return userId;
            }
            return null;
        }
    }
}