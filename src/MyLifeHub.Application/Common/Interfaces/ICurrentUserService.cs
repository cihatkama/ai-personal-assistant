namespace MyLifeHub.Application.Common.Interfaces;

/// <summary>
/// NFR-GUV-01: Oturum açmış kullanıcının kimliğini servis katmanına taşır.
/// </summary>
public interface ICurrentUserService
{
    string UserId { get; }
    bool IsAuthenticated { get; }
}
