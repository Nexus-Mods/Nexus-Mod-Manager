using System.Collections.Generic;

namespace Nexus.Client.ModManagement
{
	/// <summary>Maps implicit destinations for new basic installs before staging or deployment.</summary>
	public interface IBasicInstallFileMappingProvider
	{
		/// <summary>Returns the selected archive sources with any game-specific destination mappings applied.</summary>
		List<KeyValuePair<string, string>> MapBasicInstallDestinations(List<KeyValuePair<string, string>> files);
	}
}
