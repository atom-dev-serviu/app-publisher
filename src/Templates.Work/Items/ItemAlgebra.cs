using Templates.Spaces.Definitions;
using Templates.Work.Items.Features;
using VSlices.Work.Algebra;

namespace Templates.Work.Items;

// A composed runtime implements the minimal capability contract owned by each Feature.
public sealed record ItemAlgebra(
    PointReader<Item, ItemId> Reader,
    PointWriter<Item> Writer,
    PointRemover<Item, ItemId> Remover) :
    CreateItem.Algebra,
    ReadItem.Algebra,
    UpdateItem.Algebra,
    DeleteItem.Algebra;
