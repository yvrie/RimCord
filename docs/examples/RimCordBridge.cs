// Optional RimCord support without referencing RimCord.dll.
//
// Copy this one file into your mod. Nothing in it names a RimCord type, so your mod loads and runs the same when
// RimCord is not installed. It looks RimCord up once, turns its entry points into delegates once, and every call after
// that is an ordinary delegate call (no reflection per call).
//
//   if (RimCordBridge.Connect("your.package.id", "Your Mod", "1.0.0"))
//   {
//       RimCordBridge.PublishEvent("my_event", "Ship in trouble", "Hull at 12%", priority: 60);
//   }
//
// Every method returns false (or does nothing) when RimCord is missing, too old, switched off for your mod, or throws.
// Results are RimCord.API.ApiResult values as int: 0 Ok, 1 InvalidArgument, 2 NotRegistered, 3 Duplicate, 4 IncompatibleApi,
// 5 Disabled, 6 Suspended, 7 RateLimited, 8 LimitReached, 9 Unavailable.

using System;
using System.Reflection;

namespace Example.Integration
{
    public static class RimCordBridge
    {
        private const string AssemblyName = "RimCord";
        private const string EntryType = "RimCord.API.RimCordSimpleApi";
        private const int SupportedMajor = 1;

        private static bool bound;
        private static string packageId;

        private static Func<string, string, string, string, int> register;
        private static Func<string, int> unregister;
        private static Func<string, string, string, string, int, int, int, bool, int> publish;
        private static Func<string, string, int> cancel;
        private static Func<string, string, Func<string>, int, int, int> registerProvider;
        private static Func<string, string, string, string, Func<string>, int, int> registerPlaceholder;
        private static Func<string, bool> hasCapability;

        public static bool IsConnected { get; private set; }

        public static string ApiVersion { get; private set; }

        public static bool Connect(string package, string displayName, string version)
        {
            if (IsConnected) return true;
            try
            {
                if (!bound) Bind(FindRimCord());
                if (register == null) return false;
                int result = register(package, displayName, version, "1.0");
                // 0 = registered, 3 = this package id was already registered earlier (for example after a reload)
                if (result != 0 && result != 3) return false;
                packageId = package;
                IsConnected = true;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        public static bool TryBind(Assembly assembly) => Bind(assembly);

        public static bool HasCapability(string capability)
        {
            try { return hasCapability != null && hasCapability(capability); }
            catch (Exception) { return false; }
        }

        public static bool PublishEvent(string id, string details, string state = null, int priority = 40, int minSeconds = 15,
            int maxAgeSeconds = 180, bool persistent = false)
            => Call(() => publish(packageId, id, details, state, priority, minSeconds, maxAgeSeconds, persistent));

        public static bool CancelEvent(string id) => Call(() => cancel(packageId, id));

        public static bool RegisterActivity(string id, Func<string> text, int priority = 40, int intervalSeconds = 15)
            => Call(() => registerProvider(packageId, id, text, priority, intervalSeconds));

        public static bool RegisterPlaceholder(string name, string displayName, string description, Func<string> resolver, int refreshSeconds = 10)
            => Call(() => registerPlaceholder(packageId, name, displayName, description, resolver, refreshSeconds));

        public static bool Disconnect()
        {
            if (!IsConnected) return false;
            IsConnected = false;
            try { return unregister(packageId) == 0; }
            catch (Exception) { return false; }
        }

        private static bool Call(Func<int> action)
        {
            if (!IsConnected) return false;
            try { return action() == 0; }
            catch (Exception) { return false; }
        }

        private static Assembly FindRimCord()
        {
            foreach (var assembly in AppDomain.CurrentDomain.GetAssemblies())
                if (string.Equals(assembly.GetName().Name, AssemblyName, StringComparison.Ordinal)) return assembly;
            return null;
        }

        private static bool Bind(Assembly assembly)
        {
            bound = true;
            register = null;
            if (assembly == null) return false;
            try
            {
                var type = assembly.GetType(EntryType, false);
                if (type == null) return false;

                string version = (string)type.GetProperty("ApiVersionText", BindingFlags.Public | BindingFlags.Static)?.GetValue(null, null);
                if (version == null || !Version.TryParse(version, out var parsed) || parsed.Major != SupportedMajor) return false;

                register = Bind<Func<string, string, string, string, int>>(type, "RegisterIntegration");
                unregister = Bind<Func<string, int>>(type, "UnregisterIntegration");
                publish = Bind<Func<string, string, string, string, int, int, int, bool, int>>(type, "PublishEvent");
                cancel = Bind<Func<string, string, int>>(type, "CancelEvent");
                registerProvider = Bind<Func<string, string, Func<string>, int, int, int>>(type, "RegisterActivityProvider");
                registerPlaceholder = Bind<Func<string, string, string, string, Func<string>, int, int>>(type, "RegisterPlaceholder");
                hasCapability = Bind<Func<string, bool>>(type, "HasCapability");
                if (register == null || unregister == null || publish == null || cancel == null || registerProvider == null
                    || registerPlaceholder == null || hasCapability == null)
                {
                    register = null;
                    return false;
                }
                ApiVersion = version;
                return true;
            }
            catch (Exception)
            {
                register = null;
                return false;
            }
        }

        private static T Bind<T>(Type type, string method) where T : class
        {
            var args = typeof(T).GetGenericArguments();
            var parameters = new Type[args.Length - 1];
            Array.Copy(args, parameters, parameters.Length);
            var info = type.GetMethod(method, BindingFlags.Public | BindingFlags.Static, null, parameters, null);
            return info == null ? null : Delegate.CreateDelegate(typeof(T), info, false) as T;
        }
    }
}
