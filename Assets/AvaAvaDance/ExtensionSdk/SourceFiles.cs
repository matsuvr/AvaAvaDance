using System;

namespace Ava.Extensions
{
    public sealed class SourceFiles
    {
        public string Owner, Name, Asset, Folder;
        public Func<string,bool> Exists;
        public Func<string,byte[]> Read;
        public Func<string,int,byte[]> ReadBounded;
    }
    public interface IAssetCatalog
    {
        long SourceRevision {get;}
        SourceFiles[] Sources();
    }
}
