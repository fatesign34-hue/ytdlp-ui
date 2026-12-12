using IDM_UltraV3Pro.Models.Dependencies;

namespace IDM_UltraV3Pro.Services.Dependencies;

public interface IAuthenticodeVerificationService
{
    AuthenticodeStatus Verify(string executablePath);
}
