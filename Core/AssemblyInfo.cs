using System.Runtime.CompilerServices;

// Let the existing test host inject filesystem and transport failures without production test endpoints.
[assembly: InternalsVisibleTo("Checks")]
