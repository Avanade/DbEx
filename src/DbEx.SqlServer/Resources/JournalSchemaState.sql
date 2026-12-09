SELECT TOP (1) [ScriptName]
FROM [{{JournalSchema}}].[{{JournalTable}}]
WHERE [ScriptName] LIKE N'DbEx:Schema:%'
ORDER BY [Id] DESC
