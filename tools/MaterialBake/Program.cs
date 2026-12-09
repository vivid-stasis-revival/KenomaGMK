using System.Security.Cryptography;
using KenomaGMK.Graphics.Scene;
using System.Text.Json;
using System.Text.RegularExpressions;
using KenomaGMK.SDL3;

// The input catalog identifies supplied sources, not a host executable. No game data is embedded.
if(args.Length!=2)throw new ArgumentException("MaterialBake <source-list.json> <empty-output-directory>");
string dest=Path.GetFullPath(args[1]);
if(Directory.Exists(dest)&&Directory.EnumerateFileSystemEntries(dest).Any()) throw new IOException("Output directory must be empty.");
Directory.CreateDirectory(dest);
var catalog=new List<object>();
var identifiers=new HashSet<string>(StringComparer.OrdinalIgnoreCase);
foreach(var entry in JsonSerializer.Deserialize<JsonElement[]>(File.ReadAllBytes(args[0]))!)
{
    string name=entry.GetProperty("name").GetString()!, path=entry.GetProperty("source").GetString()!;
    string hash=Convert.ToHexStringLower(SHA256.HashData(File.ReadAllBytes(path)));
    if(entry.TryGetProperty("sourceSha256",out var declared)&&declared.GetString()!=hash)
        throw new InvalidDataException("Source digest mismatch: "+name);
    Bake(name,path,hash,GameMakerShader.AdaptGml(File.ReadAllText(path)));
}
foreach(var (name,source) in new[]{(BuiltinMaterial.Posterize,BuiltinMaterial.PosterizeFragmentSource),
                                     (BuiltinMaterial.Combine,BuiltinMaterial.CombineFragmentSource),(BuiltinMaterial.CopyTint,BuiltinMaterial.CopyTintFragmentSource)})
    Bake(name,"kenoma://"+name,Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(source))),source);

void Bake(string name,string path,string hash,string source)
{
    if(!Regex.IsMatch(name,@"^[A-Za-z0-9_-]+$")||!identifiers.Add(name))throw new InvalidDataException("Invalid or duplicate material name: "+name);
    // In a full-surface draw, any vertex tint is constant over the primitive.
    // Preserve varying semantics for geometric draws; this package targets constant-tint surface passes.
    string code=Regex.Replace(source,@"/\*[\s\S]*?\*/|//[^\r\n]*","");
    if(Regex.Matches(code,@"\bv_vColour\b").Count>1)
        source=Regex.Replace(source,@"\bin\s+vec4\s+v_vColour\s*;","uniform vec4 __nativeVertexColor;\n#define v_vColour __nativeVertexColor\n");
    try
    {
        var material=ShaderSourceCompiler.Translate(source,false,PackedShaderFormat.SpirV);
        var fields=new List<object>();
        for(int i=0;i<material.Uniforms.Length;)
        {
            var u=material.Uniforms[i];
            string id=u.Name;int count=1;
            if(id.EndsWith("[0]",StringComparison.Ordinal))
            {
                id=id[..^3];
                while(i+count<material.Uniforms.Length&&material.Uniforms[i+count].Name==$"{id}[{count}]")count++;
            }
            int components=u.Type switch{"float" or "int" or "bool"=>1,"vec2"=>2,"vec3"=>3,"vec4"=>4,_=>throw new InvalidDataException(u.Type)};
            fields.Add(new{name=id,offset=u.Offset/16,components,count,type=u.Type});
            i+=count;
        }
        File.WriteAllBytes(Path.Combine(dest,name+".frag.spv"),material.SpirV);
        catalog.Add(new{name,source=path,sourceSha256=hash,vectors=material.Uniforms.Length,fields,samplers=material.Samplers,typedUniforms=true});
    }
    catch(Exception e){throw new InvalidDataException("Cannot compile "+name+" from "+path,e);}
}
File.WriteAllText(Path.Combine(dest,"catalog.json"),JsonSerializer.Serialize(catalog,new JsonSerializerOptions{WriteIndented=true}));
Console.WriteLine($"Baked {catalog.Count} material programs.");
