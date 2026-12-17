using System.Text.Json;
using PCL;
try {
 if(args.Length is <1 or >2) throw new ArgumentException("Provide the actual native payload path and optional display name.");
 var displayName=args.Length==2 ? args[1] : "PCL Living Fork";
 var identity=ModernBundleIdentity.Read(args[0]);
 if(!ModernBundleIdentity.IsLivingExecutable(args[0],displayName)) throw new InvalidDataException("Not a supported genuine LF native payload: "+JsonSerializer.Serialize(identity));
 Console.WriteLine(JsonSerializer.Serialize(identity));
 return 0;
} catch(Exception error) {Console.Error.WriteLine(error.GetType().Name+": "+error.Message);return 1;}
