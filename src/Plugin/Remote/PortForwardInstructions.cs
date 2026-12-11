using System.Collections.Generic;

namespace Dd2CouchCoopPlus.Plugin.Remote
{
    public sealed class InstructionSet
    {
        public string Title;
        public List<string> Steps = new List<string>();
    }

    /// <summary>Generic "forward a port yourself" steps. Wording fits most home routers; no vendor claims.</summary>
    public static class PortForwardInstructions
    {
        /// <param name="lanIp">This PC's home-network address, or null if unknown.</param>
        /// <param name="port">The TCP port the mod listens on.</param>
        /// <param name="routerIp">The router's address (default gateway), or null.</param>
        /// <param name="publicIp">Detected public address, or null.</param>
        public static InstructionSet Build(string lanIp, int port, string routerIp, string publicIp)
        {
            var s = new InstructionSet { Title = "Open the port yourself (port forwarding)" };
            string pc = string.IsNullOrEmpty(lanIp) ? "this PC's local address (shown in Windows network settings as \"IPv4 address\")" : lanIp;
            s.Steps.Add(string.IsNullOrEmpty(routerIp)
                ? "Open your router's settings page in a web browser. Its address is usually printed on a label on the router."
                : "Open your router's settings page in a web browser by typing http://" + routerIp + " into the address bar.");
            s.Steps.Add("Sign in. The router's password is usually on the same label, unless you changed it.");
            s.Steps.Add("Find the section called \"Port forwarding\". On some routers it is named \"Virtual server\", \"NAT\" or \"Applications and gaming\".");
            s.Steps.Add("Add a new rule with these values: protocol TCP, external (outside) port " + port + ", internal (inside) port " + port +
                        ", internal address " + pc + ".");
            s.Steps.Add("Save the rule. Some routers need a restart before it takes effect.");
            s.Steps.Add("If Windows asks whether to allow the game through the firewall, choose Allow.");
            s.Steps.Add("Come back to the game and start remote play.");
            s.Steps.Add(string.IsNullOrEmpty(publicIp)
                ? "Your public internet address could not be detected. Look it up on the router's status page and type it into the address field."
                : "Your public internet address looks like " + publicIp + ". If the link does not work for your friend, check the address on the router's status page and type it in.");
            s.Steps.Add("When you no longer play remotely, delete the rule in the router so the port is closed again.");
            return s;
        }
    }
}
