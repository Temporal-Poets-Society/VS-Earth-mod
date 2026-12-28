using ProtoBuf;

namespace EarthMap
{
    /// <summary>One tile of the monthly temperature layer as the server's file holds it (coded), for a player's game.</summary>
    [ProtoContract]
    public class SeasonTile
    {
        /// <summary>Cells along a tile's side in the server's file.</summary>
        [ProtoMember(1)] public int Tile;
        /// <summary>The tile's key: row of tiles from the north times tiles across, plus the column from 180°W.</summary>
        [ProtoMember(2)] public int Key;
        /// <summary>The tile's bytes as the file stores them; empty for a tile without data.</summary>
        [ProtoMember(3)] public byte[] Blob;
    }
}
