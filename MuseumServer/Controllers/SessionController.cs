using Microsoft.AspNetCore.Identity.Data;
using Microsoft.AspNetCore.Mvc;
using MuseumServer.Services;
using System.Data.Common;
using System.Threading.RateLimiting;

namespace MuseumServer.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class SessionController : ControllerBase
    {
        private static readonly PartitionedRateLimiter<string> AdminLoginLimiter =
            PartitionedRateLimiter.Create<string, string>(ipAddress =>
                RateLimitPartition.GetFixedWindowLimiter(
                    ipAddress,
                    _ => new FixedWindowRateLimiterOptions
                    {
                        PermitLimit = 5,
                        Window = TimeSpan.FromMinutes(15),
                        QueueLimit = 0,
                        AutoReplenishment = true
                    }));

        private readonly SessionService _sessionService;
        private readonly LoggingService _logging;

        public SessionController(SessionService sessionService, LoggingService logging)
        {
            _sessionService = sessionService;
            _logging = logging;
        }

        [HttpPost("register")]
        public async Task<IActionResult> Register([FromBody] SessionRequest request)
        {
            var allowedUserTypes = new[] { "guest", "admin" };

            if (string.IsNullOrWhiteSpace(request.UserType) || !allowedUserTypes.Contains(request.UserType))
                return BadRequest(new { status = "error", message = "INVALID_USER_TYPE" });

            if (request.UserType == "admin")
            {
                var ipAddress = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "unknown";
                using var lease = await AdminLoginLimiter.AcquireAsync(
                    ipAddress,
                    cancellationToken: HttpContext.RequestAborted);

                if (!lease.IsAcquired)
                {
                    return StatusCode(StatusCodes.Status429TooManyRequests, new
                    {
                        status = "error",
                        message = "TOO_MANY_LOGIN_ATTEMPTS"
                    });
                }

                return await RegisterAdminAsync(request);
            }

            try
            {
                if (request.UserType == "admin" && !_sessionService.ValidateAdminPassword(request.Password))
                    return Unauthorized(new { status = "error", message = "ADMIN_AUTH_FAIL" });

                var token = _sessionService.CreateSession(request.UserType);

                await _logging.LogAsync(request.UserType, "Login");

                return Ok(new { status = "ok", token, userType = request.UserType });
            }
            catch (Exception ex) when (IsDatabaseException(ex))
            {
                Console.Error.WriteLine($"Ошибка базы данных при авторизации: {ex}");
                return StatusCode(503, new
                {
                    status = "error",
                    message = "DATABASE_UNAVAILABLE"
                });
            }
        }

        private async Task<IActionResult> RegisterAdminAsync(SessionRequest request)
        {
            try
            {
                if (!_sessionService.ValidateAdminPassword(request.Password))
                    return Unauthorized(new { status = "error", message = "ADMIN_AUTH_FAIL" });

                var token = _sessionService.CreateSession(request.UserType);
                await _logging.LogAsync(request.UserType, "Login");

                return Ok(new { status = "ok", token, userType = request.UserType });
            }
            catch (Exception ex) when (IsDatabaseException(ex))
            {
                Console.Error.WriteLine($"Ошибка базы данных при авторизации: {ex}");
                return StatusCode(503, new
                {
                    status = "error",
                    message = "DATABASE_UNAVAILABLE"
                });
            }
        }

        private static bool IsDatabaseException(Exception exception)
        {
            for (Exception? current = exception; current != null; current = current.InnerException)
            {
                if (current is DbException)
                    return true;
            }

            return false;
        }

        [HttpGet("validate/{token}")]
        public IActionResult Validate(string token)
        {
            var session = _sessionService.GetSession(token);
            if (session == null)
                return Unauthorized(new { status = "error", message = "INVALID_SESSION" });
            return Ok(new { status = "ok", userType = session.UserType });
        }
    }

    public class SessionRequest
    {
        public string UserType { get; set; } = "guest";
        public string Password { get; set; } = "";
    }
}