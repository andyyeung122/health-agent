namespace EmailAPI.Templates;

public static class WelcomeEmail
{
    public static EmailMessage For(string to) => new(to, "Welcome to Health Agent",
        """
        Welcome to Health Agent!

        Your account is ready. Sign in any time to upload a medical bill and follow
        its review, from upload to savings.

        If you didn't create this account, you can ignore this email.

        - The Health Agent team
        """);
}
