namespace Auth.Api.Services;

public interface IEmailService
{
    Task SendEmailAsync(string toEmail, string subject, string body);
}

public class MockEmailService(ILogger<MockEmailService> logger) : IEmailService
{
    public Task SendEmailAsync(string toEmail, string subject, string body)
    {
        logger.LogInformation(
            "=== MOCK EMAIL ===\nTo: {To}\nSubject: {Subject}\nBody: {Body}\n==================",
            toEmail, subject, body);
        return Task.CompletedTask;
    }
}