# Azure (padrão): uma máquina Linux com Docker rodando a mesma stack do servidor VPS, disco de dados separado,
# IP fixo, firewall (80/443 para todos, 22 só para admin_cidr) e uma conta de armazenamento para os backups.
terraform {
  required_version = ">= 1.6"
  required_providers {
    azurerm = { source = "hashicorp/azurerm", version = "~> 4.14" }
  }
}

provider "azurerm" {
  features {}
  subscription_id = var.azure_subscription_id
}

locals {
  prefixo = "${var.nome}-${var.ambiente}"
  tamanhos = {
    pequeno = "Standard_D2s_v5"
    medio   = "Standard_D4s_v5"
    grande  = "Standard_D8s_v5"
  }
  tags = { projeto = var.nome, ambiente = var.ambiente, gerenciado_por = "terraform" }
}

resource "azurerm_resource_group" "rg" {
  name     = "rg-${local.prefixo}"
  location = var.azure_regiao
  tags     = local.tags
}

resource "azurerm_virtual_network" "rede" {
  name                = "vnet-${local.prefixo}"
  address_space       = ["10.20.0.0/16"]
  location            = azurerm_resource_group.rg.location
  resource_group_name = azurerm_resource_group.rg.name
  tags                = local.tags
}

resource "azurerm_subnet" "app" {
  name                 = "snet-app"
  resource_group_name  = azurerm_resource_group.rg.name
  virtual_network_name = azurerm_virtual_network.rede.name
  address_prefixes     = ["10.20.1.0/24"]
}

resource "azurerm_network_security_group" "firewall" {
  name                = "nsg-${local.prefixo}"
  location            = azurerm_resource_group.rg.location
  resource_group_name = azurerm_resource_group.rg.name
  tags                = local.tags

  security_rule {
    name                       = "ssh-admin"
    priority                   = 100
    direction                  = "Inbound"
    access                     = "Allow"
    protocol                   = "Tcp"
    source_port_range          = "*"
    destination_port_range     = "22"
    source_address_prefix      = var.admin_cidr
    destination_address_prefix = "*"
  }

  security_rule {
    name                       = "web"
    priority                   = 110
    direction                  = "Inbound"
    access                     = "Allow"
    protocol                   = "*"
    source_port_range          = "*"
    destination_port_ranges    = ["80", "443"]
    source_address_prefix      = "*"
    destination_address_prefix = "*"
  }
}

resource "azurerm_public_ip" "ip" {
  name                = "pip-${local.prefixo}"
  location            = azurerm_resource_group.rg.location
  resource_group_name = azurerm_resource_group.rg.name
  allocation_method   = "Static"
  sku                 = "Standard"
  tags                = local.tags
}

resource "azurerm_network_interface" "nic" {
  name                = "nic-${local.prefixo}"
  location            = azurerm_resource_group.rg.location
  resource_group_name = azurerm_resource_group.rg.name
  tags                = local.tags

  ip_configuration {
    name                          = "principal"
    subnet_id                     = azurerm_subnet.app.id
    private_ip_address_allocation = "Dynamic"
    public_ip_address_id          = azurerm_public_ip.ip.id
  }
}

resource "azurerm_network_interface_security_group_association" "nic_firewall" {
  network_interface_id      = azurerm_network_interface.nic.id
  network_security_group_id = azurerm_network_security_group.firewall.id
}

resource "azurerm_linux_virtual_machine" "vm" {
  name                  = "vm-${local.prefixo}"
  location              = azurerm_resource_group.rg.location
  resource_group_name   = azurerm_resource_group.rg.name
  size                  = local.tamanhos[var.tamanho]
  admin_username        = "azureuser"
  network_interface_ids = [azurerm_network_interface.nic.id]
  tags                  = local.tags

  admin_ssh_key {
    username   = "azureuser"
    public_key = var.ssh_public_key
  }

  os_disk {
    caching              = "ReadWrite"
    storage_account_type = "Premium_LRS"
    disk_size_gb         = 64
  }

  source_image_reference {
    publisher = "Canonical"
    offer     = "ubuntu-24_04-lts"
    sku       = "server"
    version   = "latest"
  }

  custom_data = base64encode(templatefile("${path.module}/../comum/cloud-init.yaml.tftpl", {
    ssh_public_key = var.ssh_public_key
    disco_dados    = "/dev/disk/azure/scsi1/lun0"
    repositorio    = var.repositorio
  }))
}

resource "azurerm_managed_disk" "dados" {
  name                 = "disk-${local.prefixo}-dados"
  location             = azurerm_resource_group.rg.location
  resource_group_name  = azurerm_resource_group.rg.name
  storage_account_type = "Premium_LRS"
  create_option        = "Empty"
  disk_size_gb         = var.disco_dados_gb
  tags                 = local.tags

  lifecycle {
    prevent_destroy = true # os dados da plataforma ficam aqui
  }
}

resource "azurerm_virtual_machine_data_disk_attachment" "dados" {
  managed_disk_id    = azurerm_managed_disk.dados.id
  virtual_machine_id = azurerm_linux_virtual_machine.vm.id
  lun                = 0
  caching            = "ReadOnly"
}

# Cópia externa dos backups (scripts/enviar-backup.sh): versionamento e exclusão reversível por 30 dias.
resource "azurerm_storage_account" "backups" {
  name                            = substr(replace("st${var.nome}${var.ambiente}bkp", "-", ""), 0, 24)
  location                        = azurerm_resource_group.rg.location
  resource_group_name             = azurerm_resource_group.rg.name
  account_tier                    = "Standard"
  account_replication_type        = "GRS"
  min_tls_version                 = "TLS1_2"
  allow_nested_items_to_be_public = false
  https_traffic_only_enabled      = true
  tags                            = local.tags

  blob_properties {
    versioning_enabled = true
    delete_retention_policy {
      days = 30
    }
    container_delete_retention_policy {
      days = 30
    }
  }
}

resource "azurerm_storage_container" "backups" {
  name                  = "backups"
  storage_account_id    = azurerm_storage_account.backups.id
  container_access_type = "private"
}
