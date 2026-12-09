SELECT "scriptname"
FROM "{{JournalSchema}}"."{{JournalTable}}"
WHERE "scriptname" LIKE 'DbEx:Schema:%'
ORDER BY schemaversionsid DESC
LIMIT 1
