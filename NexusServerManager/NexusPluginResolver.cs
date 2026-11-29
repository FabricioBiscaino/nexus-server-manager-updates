using System;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;

namespace WindowsGSM.Functions
{
    internal static class NexusPluginResolver
    {
        internal static Type Resolve(Assembly assembly, string name)
        {
            if (!Regex.IsMatch(name ?? "", @"^[A-Za-z][A-Za-z0-9_]{0,63}$"))
                throw new InvalidDataException("Identificador de plugin inválido.");
            var type = assembly.GetType("Nexus.Plugins." + name)
                ?? assembly.GetType("WindowsGSM.Plugins." + name);
            if (type == null || !type.IsPublic || type.IsAbstract)
                throw new InvalidDataException("Classe de plugin não encontrada. Use Nexus.Plugins." + name + ".");
            return type;
        }

        internal static object Create(Type type, ServerConfig config)
        {
            if (type == null) throw new InvalidDataException("O plugin não informou uma classe válida.");
            var modern = type.GetConstructor(new[] { typeof(global::Nexus.ServerConfig) });
            if (modern != null)
                return modern.Invoke(new object[] { global::Nexus.ServerConfig.Wrap(config) });
            // Keep existing constructors and source plugins working unchanged.
            return Activator.CreateInstance(type, new object[] { config });
        }
    }
}
