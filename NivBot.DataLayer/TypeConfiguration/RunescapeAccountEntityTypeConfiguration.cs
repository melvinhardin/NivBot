using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using NivBot.DataLayer.Models;

namespace NivBot.DataLayer.TypeConfiguration;

public class RunescapeAccountEntityTypeConfiguration : IEntityTypeConfiguration<RunescapeAccount>
{
    public void Configure(EntityTypeBuilder<RunescapeAccount> builder)
    {
        builder
            .HasKey(x => x.Id);
        builder
            .Property(x => x.Id)
            .ValueGeneratedOnAdd();
        builder
            .HasIndex(x => x.RunescapeName)
            .IsUnique();

        // The property was called syncedColLog, the column keeps that name so no migration is needed.
        builder
            .Property(x => x.SyncedCollectionLog)
            .HasColumnName("syncedColLog");

        builder
            .HasOne(x => x.GoodplaceUser)
            .WithMany(x => x.RunescapeAccounts)
            .HasForeignKey(x => x.GoodplaceUserId)
            .OnDelete(DeleteBehavior.Cascade);
    }
}
