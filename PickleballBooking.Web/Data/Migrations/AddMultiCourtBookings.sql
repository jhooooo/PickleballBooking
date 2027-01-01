BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20270101155247_AddMultiCourtBookings'
)
BEGIN
    ALTER TABLE [Bookings] ADD [ParentBookingId] bigint NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20270101155247_AddMultiCourtBookings'
)
BEGIN
    EXEC(N'
    IF EXISTS (
        SELECT 1 FROM [Bookings]
        WHERE [CancelledUtc] IS NULL
        GROUP BY [UserId], [StartUtc]
        HAVING COUNT(*) > 2
    )
        THROW 51001, ''Cannot merge more than two active courts in one booking.'', 1;

    WITH [GroupedBookings] AS (
        SELECT [Id],
            MIN([Id]) OVER (PARTITION BY [UserId], [StartUtc]) AS [FirstId]
        FROM [Bookings]
        WHERE [CancelledUtc] IS NULL
    )
    UPDATE [booking]
    SET [ParentBookingId] = [grouped].[FirstId]
    FROM [Bookings] AS [booking]
    INNER JOIN [GroupedBookings] AS [grouped] ON [booking].[Id] = [grouped].[Id]
    WHERE [grouped].[Id] <> [grouped].[FirstId];
    ');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20270101155247_AddMultiCourtBookings'
)
BEGIN
    CREATE INDEX [IX_Bookings_ParentBookingId] ON [Bookings] ([ParentBookingId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20270101155247_AddMultiCourtBookings'
)
BEGIN
    ALTER TABLE [Bookings] ADD CONSTRAINT [FK_Bookings_Bookings_ParentBookingId] FOREIGN KEY ([ParentBookingId]) REFERENCES [Bookings] ([Id]) ON DELETE NO ACTION;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20270101155247_AddMultiCourtBookings'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20270101155247_AddMultiCourtBookings', N'10.0.16');
END;

COMMIT;
GO
