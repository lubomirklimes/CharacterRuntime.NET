using System.Runtime.CompilerServices;

// The headless runtime tests exercise internal state machines (balloon controller, speech pacing) directly.
[assembly: InternalsVisibleTo("CharacterRuntime.Tests")]
