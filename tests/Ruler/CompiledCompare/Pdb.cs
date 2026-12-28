// Portable-PDB document, sequence-point and local-scope decoding (Earth SU-0013, plan 13.4 / 13.9 point 2).
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

static class PdbReader
{
    public static PdbModel Read(string path, AssemblyModel assembly)
    {
        using var stream = File.OpenRead(path);
        using var provider = MetadataReaderProvider.FromPortablePdbStream(stream);
        var pdb = provider.GetMetadataReader();
        if (pdb.MethodDebugInformation.Count != assembly.MethodCount)
            throw new CompareFailure($"PDB method count {pdb.MethodDebugInformation.Count} does not match assembly method count {assembly.MethodCount}: {path}");
        var result = new PdbModel();
        foreach (var handle in pdb.Documents)
        {
            var document = pdb.GetDocument(handle);
            result.Documents.Add(new DocumentModel
            {
                Row = MetadataTokens.GetRowNumber(handle),
                Name = pdb.GetString(document.Name),
                HashAlgorithm = pdb.GetGuid(document.HashAlgorithm).ToString(),
                Checksum = Convert.ToHexString(pdb.GetBlobBytes(document.Hash)).ToLowerInvariant(),
                Language = pdb.GetGuid(document.Language).ToString(),
            });
        }
        foreach (var type in assembly.Types)
        {
            foreach (var method in type.Methods)
            {
                var debug = pdb.GetMethodDebugInformation(MetadataTokens.MethodDebugInformationHandle(method.Row));
                var model = new PdbMethodModel { Key = method.Key };
                var documents = new HashSet<string>(StringComparer.Ordinal);
                foreach (var point in debug.GetSequencePoints())
                {
                    string checksum = "(nil)";
                    if (!point.Document.IsNil)
                    {
                        checksum = Checksum(pdb, point.Document);
                        if (documents.Add(checksum)) model.DocumentChecksums.Add(checksum);
                    }
                    model.Details.Add($"sequence point IL_{point.Offset:x4} document={checksum} hidden={point.IsHidden} {point.StartLine}:{point.StartColumn}-{point.EndLine}:{point.EndColumn}");
                }
                foreach (var scopeHandle in pdb.GetLocalScopes(MetadataTokens.MethodDebugInformationHandle(method.Row)))
                {
                    var scope = pdb.GetLocalScope(scopeHandle);
                    model.Details.Add($"scope {scope.StartOffset}+{scope.Length}");
                    foreach (var variableHandle in scope.GetLocalVariables())
                    {
                        var variable = pdb.GetLocalVariable(variableHandle);
                        model.Details.Add($"variable {pdb.GetString(variable.Name)} index={variable.Index} attributes={variable.Attributes}");
                    }
                    foreach (var constantHandle in scope.GetLocalConstants())
                    {
                        var constant = pdb.GetLocalConstant(constantHandle);
                        model.Details.Add($"constant {pdb.GetString(constant.Name)} signature={Convert.ToHexString(pdb.GetBlobBytes(constant.Signature)).ToLowerInvariant()}");
                    }
                }
                result.MethodsByKey.Add(method.Key, model);
            }
        }
        return result;
    }

    static string Checksum(MetadataReader pdb, DocumentHandle handle) => Convert.ToHexString(pdb.GetBlobBytes(pdb.GetDocument(handle).Hash)).ToLowerInvariant();
}
