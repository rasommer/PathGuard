namespace PathGuard.Core.Storage;

public interface IValueProtector
{
    bool IsProtected(string value);
    string Protect(string value);
    string Unprotect(string protectedValue);
}
