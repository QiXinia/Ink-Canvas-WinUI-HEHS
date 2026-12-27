import java.net.SocketPermission;
import java.net.URLPermission;
import java.security.Permission;

/** Fail closed if the local JDK ignored the offline policy. This probe never opens a socket. */
@SuppressWarnings("removal")
public final class OfflineProbe {
    private static void denied(Permission permission) {
        SecurityManager manager = System.getSecurityManager();
        if (manager == null) throw new AssertionError("Missing reference security policy");
        try {
            manager.checkPermission(permission);
        } catch (SecurityException expected) {
            return;
        }
        throw new AssertionError("Network access permitted");
    }

    public static void main(String[] args) {
        denied(new SocketPermission("127.0.0.1:443", "connect,resolve"));
        denied(new URLPermission("https://127.0.0.1/"));
    }
}
