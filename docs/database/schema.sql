IF OBJECT_ID(N'[__EFMigrationsHistory]') IS NULL
BEGIN
    CREATE TABLE [__EFMigrationsHistory] (
        [MigrationId] nvarchar(150) NOT NULL,
        [ProductVersion] nvarchar(32) NOT NULL,
        CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
    );
END;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [AlertRules] (
        [Id] int NOT NULL IDENTITY,
        [Name] nvarchar(200) NOT NULL,
        [RuleType] int NOT NULL,
        [Threshold] float NOT NULL,
        [WindowMinutes] int NOT NULL,
        [Severity] int NOT NULL,
        [Channels] int NOT NULL,
        [Recipients] nvarchar(1000) NULL,
        [CooldownMinutes] int NOT NULL,
        [Enabled] bit NOT NULL,
        CONSTRAINT [PK_AlertRules] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [ApiModules] (
        [Id] int NOT NULL IDENTITY,
        [ModuleName] nvarchar(100) NOT NULL,
        [DisplayName] nvarchar(200) NOT NULL,
        [Icon] nvarchar(60) NULL,
        [Description] nvarchar(max) NULL,
        [ScreenName] nvarchar(200) NULL,
        [ShowInNav] bit NOT NULL,
        [SortOrder] int NOT NULL,
        CONSTRAINT [PK_ApiModules] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [AuditLogs] (
        [Id] int NOT NULL IDENTITY,
        [TimestampUtc] datetime2 NOT NULL,
        [UserName] nvarchar(200) NOT NULL,
        [Category] nvarchar(50) NOT NULL,
        [Action] nvarchar(200) NOT NULL,
        [Target] nvarchar(400) NULL,
        [Details] nvarchar(4000) NULL,
        [IpAddress] nvarchar(64) NULL,
        [Success] bit NOT NULL,
        CONSTRAINT [PK_AuditLogs] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [DashboardCaches] (
        [Id] int NOT NULL IDENTITY,
        [Key] nvarchar(200) NOT NULL,
        [PayloadJson] nvarchar(max) NOT NULL,
        [UpdatedUtc] datetime2 NOT NULL,
        [ExpiresUtc] datetime2 NULL,
        CONSTRAINT [PK_DashboardCaches] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [IncidentActions] (
        [Id] int NOT NULL IDENTITY,
        [IncidentKey] nvarchar(100) NOT NULL,
        [ActionType] int NOT NULL,
        [UserName] nvarchar(200) NOT NULL,
        [Value] nvarchar(2000) NULL,
        [CreatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_IncidentActions] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [ReportSchedules] (
        [Id] int NOT NULL IDENTITY,
        [Name] nvarchar(200) NOT NULL,
        [ReportType] int NOT NULL,
        [Frequency] int NOT NULL,
        [Format] int NOT NULL,
        [Recipients] nvarchar(1000) NOT NULL,
        [NextRunUtc] datetime2 NOT NULL,
        [LastRunUtc] datetime2 NULL,
        [LastStatus] nvarchar(max) NULL,
        [Enabled] bit NOT NULL,
        [CreatedBy] nvarchar(max) NULL,
        CONSTRAINT [PK_ReportSchedules] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [Roles] (
        [Id] int NOT NULL IDENTITY,
        [Name] nvarchar(50) NOT NULL,
        [Description] nvarchar(max) NULL,
        CONSTRAINT [PK_Roles] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [AlertHistories] (
        [Id] int NOT NULL IDENTITY,
        [RuleId] int NULL,
        [RuleType] int NOT NULL,
        [Severity] int NOT NULL,
        [Title] nvarchar(300) NOT NULL,
        [Message] nvarchar(max) NOT NULL,
        [SourceKey] nvarchar(200) NULL,
        [RaisedUtc] datetime2 NOT NULL,
        [AcknowledgedBy] nvarchar(max) NULL,
        [AcknowledgedUtc] datetime2 NULL,
        [NotificationStatus] nvarchar(max) NULL,
        CONSTRAINT [PK_AlertHistories] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_AlertHistories_AlertRules_RuleId] FOREIGN KEY ([RuleId]) REFERENCES [AlertRules] ([Id]) ON DELETE SET NULL
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [ApiEndpoints] (
        [Id] int NOT NULL IDENTITY,
        [ModuleId] int NOT NULL,
        [EndpointName] nvarchar(500) NOT NULL,
        [HttpMethod] nvarchar(10) NOT NULL,
        [RelativeUrl] nvarchar(450) NOT NULL,
        [Description] nvarchar(max) NULL,
        [RequestSchema] nvarchar(max) NULL,
        [ResponseSchema] nvarchar(max) NULL,
        [Kind] int NOT NULL,
        [Enabled] bit NOT NULL,
        [IsSensitive] bit NOT NULL,
        CONSTRAINT [PK_ApiEndpoints] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ApiEndpoints_ApiModules_ModuleId] FOREIGN KEY ([ModuleId]) REFERENCES [ApiModules] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [Users] (
        [Id] int NOT NULL IDENTITY,
        [Username] nvarchar(200) NOT NULL,
        [DisplayName] nvarchar(200) NULL,
        [Email] nvarchar(256) NULL,
        [RoleId] int NOT NULL,
        [IsActive] bit NOT NULL,
        [Theme] nvarchar(20) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [LastLoginUtc] datetime2 NULL,
        CONSTRAINT [PK_Users] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_Users_Roles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [Roles] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [ApiMappings] (
        [Id] int NOT NULL IDENTITY,
        [ApiEndpointId] int NOT NULL,
        [ScreenName] nvarchar(200) NOT NULL,
        [WidgetType] int NOT NULL,
        [RefreshInterval] int NOT NULL,
        [ExecutionMode] int NOT NULL,
        CONSTRAINT [PK_ApiMappings] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ApiMappings_ApiEndpoints_ApiEndpointId] FOREIGN KEY ([ApiEndpointId]) REFERENCES [ApiEndpoints] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [FavoriteAtms] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [AtmId] nvarchar(100) NOT NULL,
        [AtmName] nvarchar(max) NULL,
        [CreatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_FavoriteAtms] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_FavoriteAtms_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [SavedSearches] (
        [Id] int NOT NULL IDENTITY,
        [UserId] int NOT NULL,
        [Name] nvarchar(200) NOT NULL,
        [SearchType] nvarchar(50) NOT NULL,
        [QueryJson] nvarchar(max) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_SavedSearches] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_SavedSearches_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [Users] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE TABLE [ApiFieldMappings] (
        [Id] int NOT NULL IDENTITY,
        [ApiMappingId] int NOT NULL,
        [FieldPath] nvarchar(300) NOT NULL,
        [Label] nvarchar(200) NOT NULL,
        [WidgetType] int NOT NULL,
        [Aggregation] nvarchar(20) NULL,
        CONSTRAINT [PK_ApiFieldMappings] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_ApiFieldMappings_ApiMappings_ApiMappingId] FOREIGN KEY ([ApiMappingId]) REFERENCES [ApiMappings] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AlertHistories_RaisedUtc] ON [AlertHistories] ([RaisedUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AlertHistories_RuleId] ON [AlertHistories] ([RuleId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AlertHistories_RuleType_SourceKey_RaisedUtc] ON [AlertHistories] ([RuleType], [SourceKey], [RaisedUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ApiEndpoints_HttpMethod_RelativeUrl] ON [ApiEndpoints] ([HttpMethod], [RelativeUrl]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_ApiEndpoints_ModuleId] ON [ApiEndpoints] ([ModuleId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_ApiFieldMappings_ApiMappingId] ON [ApiFieldMappings] ([ApiMappingId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_ApiMappings_ApiEndpointId] ON [ApiMappings] ([ApiEndpointId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_ApiModules_ModuleName] ON [ApiModules] ([ModuleName]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AuditLogs_Category_TimestampUtc] ON [AuditLogs] ([Category], [TimestampUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AuditLogs_TimestampUtc] ON [AuditLogs] ([TimestampUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_AuditLogs_UserName] ON [AuditLogs] ([UserName]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_DashboardCaches_Key] ON [DashboardCaches] ([Key]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_FavoriteAtms_UserId_AtmId] ON [FavoriteAtms] ([UserId], [AtmId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_IncidentActions_IncidentKey] ON [IncidentActions] ([IncidentKey]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Roles_Name] ON [Roles] ([Name]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_SavedSearches_UserId] ON [SavedSearches] ([UserId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE INDEX [IX_Users_RoleId] ON [Users] ([RoleId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Users_Username] ON [Users] ([Username]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261112121018_InitialCreate'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261112121018_InitialCreate', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117144041_AddCashForecast'
)
BEGIN
    CREATE TABLE [CashDailyUsages] (
        [Id] int NOT NULL IDENTITY,
        [Day] datetime2 NOT NULL,
        [CapturedUtc] datetime2 NOT NULL,
        [AtmId] nvarchar(100) NOT NULL,
        [AtmName] nvarchar(200) NOT NULL,
        [Client] nvarchar(200) NOT NULL,
        [Withdrawals] int NOT NULL,
        [AmountWithdrawn] decimal(18,2) NOT NULL,
        [Deposits] int NOT NULL,
        [AmountDeposited] decimal(18,2) NOT NULL,
        [Partial] bit NOT NULL,
        CONSTRAINT [PK_CashDailyUsages] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117144041_AddCashForecast'
)
BEGIN
    CREATE TABLE [CashSnapshots] (
        [Id] int NOT NULL IDENTITY,
        [Day] datetime2 NOT NULL,
        [CapturedUtc] datetime2 NOT NULL,
        [AtmId] nvarchar(100) NOT NULL,
        [AtmName] nvarchar(200) NOT NULL,
        [Unit] nvarchar(50) NOT NULL,
        [UnitType] nvarchar(100) NULL,
        [Denomination] decimal(18,2) NULL,
        [Notes] bigint NOT NULL,
        CONSTRAINT [PK_CashSnapshots] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117144041_AddCashForecast'
)
BEGIN
    CREATE UNIQUE INDEX [IX_CashDailyUsages_AtmId_Day] ON [CashDailyUsages] ([AtmId], [Day]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117144041_AddCashForecast'
)
BEGIN
    CREATE INDEX [IX_CashDailyUsages_Day] ON [CashDailyUsages] ([Day]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117144041_AddCashForecast'
)
BEGIN
    CREATE UNIQUE INDEX [IX_CashSnapshots_AtmId_Day_Unit] ON [CashSnapshots] ([AtmId], [Day], [Unit]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117144041_AddCashForecast'
)
BEGIN
    CREATE INDEX [IX_CashSnapshots_Day] ON [CashSnapshots] ([Day]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261117144041_AddCashForecast'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261117144041_AddCashForecast', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261118061805_AddChequeDeposits'
)
BEGIN
    ALTER TABLE [CashDailyUsages] ADD [AmountChequeDeposited] decimal(18,2) NOT NULL DEFAULT 0.0;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261118061805_AddChequeDeposits'
)
BEGIN
    ALTER TABLE [CashDailyUsages] ADD [ChequeDeposits] int NOT NULL DEFAULT 0;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261118061805_AddChequeDeposits'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261118061805_AddChequeDeposits', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    CREATE TABLE [CashPlanOrders] (
        [Id] int NOT NULL IDENTITY,
        [OrderDay] datetime2 NOT NULL,
        [Slot] nvarchar(20) NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [CreatedBy] nvarchar(200) NOT NULL,
        [ApprovedBy] nvarchar(200) NULL,
        [ApprovedUtc] datetime2 NULL,
        [DispatchReference] nvarchar(100) NULL,
        [Notes] nvarchar(1000) NULL,
        CONSTRAINT [PK_CashPlanOrders] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    CREATE TABLE [CashPlanOverrides] (
        [Id] int NOT NULL IDENTITY,
        [AtmId] nvarchar(100) NOT NULL,
        [Type] nvarchar(30) NOT NULL,
        [PayloadJson] nvarchar(max) NOT NULL,
        [Reason] nvarchar(1000) NOT NULL,
        [CreatedBy] nvarchar(200) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [ValidUntilUtc] datetime2 NOT NULL,
        [Active] bit NOT NULL,
        CONSTRAINT [PK_CashPlanOverrides] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    CREATE TABLE [CashPlanSettings] (
        [Id] int NOT NULL IDENTITY,
        [Key] nvarchar(50) NOT NULL,
        [Json] nvarchar(max) NOT NULL,
        [UpdatedBy] nvarchar(200) NOT NULL,
        [UpdatedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_CashPlanSettings] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    CREATE TABLE [CashPlanOrderLines] (
        [Id] int NOT NULL IDENTITY,
        [OrderId] int NOT NULL,
        [AtmId] nvarchar(100) NOT NULL,
        [AtmName] nvarchar(200) NOT NULL,
        [Region] nvarchar(200) NOT NULL,
        [CurrentPct] decimal(6,2) NOT NULL,
        [ForecastPct] decimal(6,2) NOT NULL,
        [Priority] nvarchar(4) NOT NULL,
        [Risk] nvarchar(20) NOT NULL,
        [ExpectedCashoutUtc] datetime2 NULL,
        [VisitFromUtc] datetime2 NOT NULL,
        [VisitToUtc] datetime2 NOT NULL,
        [LoadsJson] nvarchar(max) NOT NULL,
        [TotalNotes] int NOT NULL,
        [TotalAmount] decimal(18,2) NOT NULL,
        [Confidence] float NOT NULL,
        [SameSiteAddOn] bit NOT NULL,
        [ManualOverride] bit NOT NULL,
        [TripNo] int NOT NULL,
        [Comments] nvarchar(2000) NOT NULL,
        CONSTRAINT [PK_CashPlanOrderLines] PRIMARY KEY ([Id]),
        CONSTRAINT [FK_CashPlanOrderLines_CashPlanOrders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [CashPlanOrders] ([Id]) ON DELETE CASCADE
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    CREATE INDEX [IX_CashPlanOrderLines_AtmId] ON [CashPlanOrderLines] ([AtmId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    CREATE INDEX [IX_CashPlanOrderLines_OrderId] ON [CashPlanOrderLines] ([OrderId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    CREATE INDEX [IX_CashPlanOrders_OrderDay_Slot] ON [CashPlanOrders] ([OrderDay], [Slot]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    CREATE INDEX [IX_CashPlanOrders_Status] ON [CashPlanOrders] ([Status]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    CREATE INDEX [IX_CashPlanOverrides_AtmId_Active] ON [CashPlanOverrides] ([AtmId], [Active]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    CREATE UNIQUE INDEX [IX_CashPlanSettings_Key] ON [CashPlanSettings] ([Key]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209071721_AddCashPlanOrders'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261209071721_AddCashPlanOrders', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209083728_AddCashHourlyUsage'
)
BEGIN
    CREATE TABLE [CashHourlyUsages] (
        [Id] int NOT NULL IDENTITY,
        [Day] datetime2 NOT NULL,
        [Hour] int NOT NULL,
        [AtmId] nvarchar(100) NOT NULL,
        [Withdrawals] int NOT NULL,
        [AmountWithdrawn] decimal(18,2) NOT NULL,
        CONSTRAINT [PK_CashHourlyUsages] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209083728_AddCashHourlyUsage'
)
BEGIN
    CREATE UNIQUE INDEX [IX_CashHourlyUsages_AtmId_Day_Hour] ON [CashHourlyUsages] ([AtmId], [Day], [Hour]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209083728_AddCashHourlyUsage'
)
BEGIN
    CREATE INDEX [IX_CashHourlyUsages_Day] ON [CashHourlyUsages] ([Day]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209083728_AddCashHourlyUsage'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261209083728_AddCashHourlyUsage', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209085110_AddCashOrderLineLocation'
)
BEGIN
    ALTER TABLE [CashPlanOrderLines] ADD [Branch] nvarchar(200) NOT NULL DEFAULT N'';
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209085110_AddCashOrderLineLocation'
)
BEGIN
    ALTER TABLE [CashPlanOrderLines] ADD [City] nvarchar(200) NOT NULL DEFAULT N'';
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209085110_AddCashOrderLineLocation'
)
BEGIN
    ALTER TABLE [CashPlanOrderLines] ADD [Location] nvarchar(400) NOT NULL DEFAULT N'';
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209085110_AddCashOrderLineLocation'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261209085110_AddCashOrderLineLocation', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209091320_AddKtcStoredResponses'
)
BEGIN
    CREATE TABLE [KtcStoredResponses] (
        [Id] int NOT NULL IDENTITY,
        [Key] nvarchar(200) NOT NULL,
        [Partition] nvarchar(200) NOT NULL,
        [Op] nvarchar(60) NOT NULL,
        [ArgsJson] nvarchar(max) NOT NULL,
        [Payload] varbinary(max) NOT NULL,
        [Bytes] int NOT NULL,
        [FreshSeconds] int NOT NULL,
        [FetchedUtc] datetime2 NOT NULL,
        [LastAttemptUtc] datetime2 NOT NULL,
        [LastAccessUtc] datetime2 NOT NULL,
        [LastError] nvarchar(500) NULL,
        CONSTRAINT [PK_KtcStoredResponses] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209091320_AddKtcStoredResponses'
)
BEGIN
    CREATE UNIQUE INDEX [IX_KtcStoredResponses_Key] ON [KtcStoredResponses] ([Key]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209091320_AddKtcStoredResponses'
)
BEGIN
    CREATE INDEX [IX_KtcStoredResponses_Partition_LastAccessUtc] ON [KtcStoredResponses] ([Partition], [LastAccessUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209091320_AddKtcStoredResponses'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261209091320_AddKtcStoredResponses', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209112637_AddKtcStoredLastFull'
)
BEGIN
    ALTER TABLE [KtcStoredResponses] ADD [LastFullUtc] datetime2 NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261209112637_AddKtcStoredLastFull'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261209112637_AddKtcStoredLastFull', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223083822_AddCashAtmProfile'
)
BEGIN
    CREATE TABLE [CashAtmProfiles] (
        [Id] int NOT NULL IDENTITY,
        [AtmId] nvarchar(100) NOT NULL,
        [AtmName] nvarchar(200) NOT NULL,
        [NormalDailyAed] decimal(18,2) NULL,
        [PeakDailyAed] decimal(18,2) NULL,
        [Mix100] float NULL,
        [Mix500] float NULL,
        [Mix1000] float NULL,
        [Max100] int NULL,
        [Max500] int NULL,
        [Max1000] int NULL,
        [SourceFile] nvarchar(260) NOT NULL,
        [ImportedBy] nvarchar(200) NOT NULL,
        [ImportedUtc] datetime2 NOT NULL,
        CONSTRAINT [PK_CashAtmProfiles] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223083822_AddCashAtmProfile'
)
BEGIN
    CREATE UNIQUE INDEX [IX_CashAtmProfiles_AtmId] ON [CashAtmProfiles] ([AtmId]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223083822_AddCashAtmProfile'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223083822_AddCashAtmProfile', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223084530_AddCashAtmFlags'
)
BEGIN
    ALTER TABLE [CashAtmProfiles] ADD [AlwaysAdd] bit NOT NULL DEFAULT CAST(0 AS bit);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223084530_AddCashAtmFlags'
)
BEGIN
    ALTER TABLE [CashAtmProfiles] ADD [DeliverySlot] nvarchar(100) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223084530_AddCashAtmFlags'
)
BEGIN
    ALTER TABLE [CashAtmProfiles] ADD [IsTg] bit NOT NULL DEFAULT CAST(0 AS bit);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223084530_AddCashAtmFlags'
)
BEGIN
    ALTER TABLE [CashAtmProfiles] ADD [NeverOrder] bit NOT NULL DEFAULT CAST(0 AS bit);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223084530_AddCashAtmFlags'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223084530_AddCashAtmFlags', N'8.0.11');
END;
GO

COMMIT;
GO

BEGIN TRANSACTION;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223093117_AddCashAtmLocation'
)
BEGIN
    ALTER TABLE [CashAtmProfiles] ADD [Emirate] nvarchar(100) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223093117_AddCashAtmLocation'
)
BEGIN
    ALTER TABLE [CashAtmProfiles] ADD [Location] nvarchar(200) NULL;
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223093117_AddCashAtmLocation'
)
BEGIN
    CREATE TABLE [CashLoadings] (
        [Id] int NOT NULL IDENTITY,
        [AtmId] nvarchar(100) NOT NULL,
        [AtmName] nvarchar(200) NOT NULL,
        [LoadedUtc] datetime2 NOT NULL,
        [Outcome] nvarchar(20) NOT NULL,
        [Status] nvarchar(20) NOT NULL,
        [Source] nvarchar(20) NOT NULL,
        [OrderId] int NULL,
        [Notes100] int NOT NULL,
        [Notes500] int NOT NULL,
        [Notes1000] int NOT NULL,
        [Remarks] nvarchar(500) NOT NULL,
        [CreatedBy] nvarchar(200) NOT NULL,
        [CreatedUtc] datetime2 NOT NULL,
        [DecidedBy] nvarchar(200) NULL,
        [DecidedUtc] datetime2 NULL,
        CONSTRAINT [PK_CashLoadings] PRIMARY KEY ([Id])
    );
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223093117_AddCashAtmLocation'
)
BEGIN
    CREATE INDEX [IX_CashLoadings_AtmId_Status_LoadedUtc] ON [CashLoadings] ([AtmId], [Status], [LoadedUtc]);
END;
GO

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261223093117_AddCashAtmLocation'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261223093117_AddCashAtmLocation', N'8.0.11');
END;
GO

COMMIT;
GO

