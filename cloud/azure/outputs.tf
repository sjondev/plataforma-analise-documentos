output "ip_publico" { value = azurerm_public_ip.ip.ip_address }
output "ssh" { value = "ssh deploy@${azurerm_public_ip.ip.ip_address}" }
output "backup_destino" { value = "azureblob:${azurerm_storage_account.backups.name}/${azurerm_storage_container.backups.name}" }
