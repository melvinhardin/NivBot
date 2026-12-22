using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NivBot.DataLayer.Models;

namespace NivBot.DataLayer.TypeConfiguration;

public class FoundItemEntityTypeConfiguration : IEntityTypeConfiguration<FoundItem>
{
    public void Configure(EntityTypeBuilder<FoundItem> builder)
    {
        builder
            .HasKey(x => x.Id);

        builder
            .HasOne(x => x.Item)
            .WithMany()
            .HasForeignKey(x => x.ItemId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .HasOne(x => x.RunescapeAccount)
            .WithMany()
            .HasForeignKey(x => x.RunescapeAccountId)
            .OnDelete(DeleteBehavior.Cascade);

        builder
            .ToTable(t => t.HasCheckConstraint("CK_FoundItem_Amount", "\"Amount\" > 0"));
    }
}
