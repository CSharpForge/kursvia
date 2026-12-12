using System.Xml.Linq;
using Kursvia.Core.Packages;

namespace Kursvia.Core.Abstractions;

/// <summary>
/// Knows one SCORM version's manifest dialect (PIP-016). Supporting another version means adding a handler, not
/// editing the reader.
/// </summary>
public interface IScormVersionHandler
{
    /// <summary>The version (and edition) this manifest declares, or null when it is not this handler's dialect.</summary>
    ScormVersion? Identify(XDocument manifest);
}
