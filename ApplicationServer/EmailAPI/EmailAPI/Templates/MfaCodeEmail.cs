namespace EmailAPI.Templates;

public static class MfaCodeEmail
{
    public static EmailMessage For(string to, string code) => new(to, "Your Health Agent sign-in code",
        $"""
        Your Health Agent sign-in code is:

            {code}

        It expires in 10 minutes. Letter case doesn't matter.

        If you didn't just try to sign in, someone may know your password: change it soon.
        Never share this code with anyone.

        - The Health Agent team
        """);
}
