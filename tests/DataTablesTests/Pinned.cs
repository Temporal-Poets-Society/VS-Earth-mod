/// <summary>
/// The tables' pinned dumps (rows and SHA-256, Tables.Sha): summits, anchors and the two stone lists dumped from the
/// compiled-in arrays of Earth 34d50ffa, before P-D's readers; regions, which were code there, from the reader of P-D's
/// data file (50796807), whose StartRegion the placement ruler measured equal to 34d50ffa's.
/// K3-R0e: canals, straits, deltas and lake-areas dumped from K3-D0 (d3e97f3a). The first three also match the existing
/// build of a99ac975 (the identical tree to c56b0af6, before D0); lake-areas matches the literal rows (1, 3.0), (10, 4.2),
/// (100, 7.0), (NaN, 12.9), transcribed from c56b0af6's TerrainModel.LakeShape if-chain and dumped with Tables.Sha.
/// Deltas are pinned again since EA-0185 (the Nile's Damietta branch and Branch.OwnCourse; the first two rows are unchanged).
/// V-R-Tables: V's tables that are fields on 02a9e801 (tree.eive, tree.legacy, the eight tree.mix rows and the four cover
/// arrays) dumped from its build, equal on baseline/su-0013-20's; tree.desert and the eleven inline soil lists from
/// --dump-literal-v, 02a9e801's DesertTree tests and Classify lists written as literal rows (VLiteral.cs).
/// </summary>
static class Pinned
{
    static readonly Dictionary<string, string> Lines = new()
    {
        ["summits"] = "summits 9 14b567468d7ca900f7284e43dcf454ae4e7af355f303d2272b9f706a3a08aaaa",
        ["regions"] = "regions 12 03d9a83f271c31828e5d9a687dc7a54154f7b8ca5a746f71e775a4c7ae38abfd",
        ["anchors"] = "anchors 5 56b9c3067a923a1f2a225455bfeca1aa1591b73ed991ac9e1c6eed476c6e6f9b",
        ["stone.rock"] = "stone.rock 5 ba0b770fa20b956a87a4cdb7f691d370896102669479b441426f177feeb9780a",
        ["stone.crushed"] = "stone.crushed 13 caaf6585577fbe5cfd23abd26949d753dada957e91ff9d83cd2aa67dbca0518b",
        ["canals"] = "canals 2 ae193f8b62278e452922270c5eaa4e76fdbf31b74302f11ee1d3555fc4113868",
        ["straits"] = "straits 5 0776e18d7f577d2cb637f5d96d9d8030c4eeab7102b6d344145b3b0e2ea52fc5",
        ["deltas"] = "deltas 3 f5c7071b04c87c7c8a65faab12efea3887d2557daa7add328ea85e4bb29e5d2e",
        ["lake-areas"] = "lake-areas 4 aa2812dfaca1beeb49ccfd7679baf24b1e3149bf15ee52cc05ea8c70da1ccbc1",
        ["tree.eive"] = "tree.eive 41 eaaec9aa28a0930e32d3af45e595414a8056948aadac5709288e594dc2469822",
        ["tree.legacy"] = "tree.legacy 23 05162fb38fb7ab708f4961f5af3302c6111820dcf84d944d277b072172c2780d",
        ["tree.mix.boreal"] = "tree.mix.boreal 9 47feb4990cc3f79546f12ee8a96322de437c614934746b3d1a4613929be7600f",
        ["tree.mix.hemiboreal"] = "tree.mix.hemiboreal 9 9f6c0729c88b089d46a9f1dcdb6b611ccf44fd8f674e632d2ab339a7376bcb0b",
        ["tree.mix.broadleaf"] = "tree.mix.broadleaf 9 45f9756685fd1f8b94b3d313415cab4f367cc786f8a9b244265987512edadac8",
        ["tree.mix.mediterranean"] = "tree.mix.mediterranean 9 3be3238e85fe1a63f13f96450fbb2e650e5c562652ebe54de13c6f60d35d90b1",
        ["tree.mix.montane"] = "tree.mix.montane 9 35705f6b6eb25e44672a1a12667142586317bf156e9413555c33622404383672",
        ["tree.mix.hot-dry"] = "tree.mix.hot-dry 9 ac4223539111d9d81be9f3d1d27a8b8da91104e9365ed677540846d5c57cd870",
        ["tree.mix.hemiboreal-regional"] = "tree.mix.hemiboreal-regional 9 ff810a4d692e59fd379066f7ece50d67eb0c10e893927cf57cbd919646e65e11",
        ["tree.mix.boreal-regional"] = "tree.mix.boreal-regional 9 184edba0531c0302b6702ff7cd2b58310122573196b9a6e84c872fd0237e30a1",
        ["tree.desert"] = "tree.desert 6 498b5c11f44faadf845bc7e28bda86b572268ad1cedd77c6c15903a19f524688",
        ["soil.sand-covers"] = "soil.sand-covers 9 5cd697de9640cb949e0cdf7bba5fbf4b59828dc2dde265ddbf409025f98f31b1",
        ["soil.dune-covers"] = "soil.dune-covers 3 5daf7bf4f2c0284b71bd6c45b1d1d295d8c0fd0b0515d4e58ff688f9a2c66d10",
        ["soil.peat-covers"] = "soil.peat-covers 3 4f700e12f8c7b0a510a9ac520c631cb42a1b40a925d8409e507d8b2338c6107a",
        ["soil.clay-covers"] = "soil.clay-covers 4 cf614ba33a8c503532aeadbd90710c2c59e3c65c629201967450282acbf8804b",
        ["soil.sandy-groups"] = "soil.sandy-groups 2 d8231229c1bb3e0c9811f954503d640cbd747c3d7dce6f5df2cca56c6935179c",
        ["soil.tight-groups"] = "soil.tight-groups 4 1569b11ebd66f5bcd29c1508f9398112ce23d90d5005f0f93c7087b9ae0f89ea",
        ["soil.sandy-top-groups"] = "soil.sandy-top-groups 3 54d36f1609158865bccca2e0892f73ecb5a34e2d961cbc58c531e99d9f789c35",
        ["soil.sandy-top-covers"] = "soil.sandy-top-covers 3 cd9a4758c9c518984caa35ed2bfba7fb05ace608ff62f6aa08c32d69ac9b6eda",
        ["soil.poor-groups"] = "soil.poor-groups 5 74b85ba72e3ba0d86ec73c22d2d5b2212135abceb1f7d26da3fff9acf5bd40e1",
        ["soil.moderately-poor-groups"] = "soil.moderately-poor-groups 12 562253f23bcaa377b28294d8f13b501b46ff99797f5a6b18bbe92fd3703bb3fa",
        ["soil.light-clay-groups"] = "soil.light-clay-groups 1 61e185fb7d62935bdf90039725dad981736152e684363b406ddef2ca73586bf5",
        ["soil.rich-groups"] = "soil.rich-groups 7 023aea54d43bae98326358547963616af7fd444b667387fa95f7dc649a6237ef",
        ["soil.rich-if-base-groups"] = "soil.rich-if-base-groups 4 e4418ded25055d1fc920bda64ec96044c35e657c69039eb5dfcfb127c3564538",
        ["soil.peat-groups"] = "soil.peat-groups 1 28025691de763a8d84cb46bee7d04ae3d492d5453ee07da15c4fe22632df9c24",
        ["soil.clay-groups"] = "soil.clay-groups 1 908297427196d92c4ed4bc139fa0098970c5069b93475173d65f000023f75790",
    };

    public static string Line(string table) => Lines[table];
}
