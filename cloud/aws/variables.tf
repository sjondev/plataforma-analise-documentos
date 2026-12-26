variable "nome" { type = string }
variable "ambiente" { type = string }
variable "tamanho" {
  type = string
  validation {
    condition     = contains(["pequeno", "medio", "grande"], var.tamanho)
    error_message = "Use pequeno, medio ou grande."
  }
}
variable "disco_dados_gb" { type = number }
variable "ssh_public_key" { type = string }
variable "admin_cidr" { type = string }
variable "repositorio" { type = string }
variable "aws_regiao" { type = string }
# Variáveis da outra nuvem: aceitas e ignoradas, para o mesmo arquivo de valores servir às duas.
variable "azure_subscription_id" {
  type    = string
  default = ""
}
variable "azure_regiao" {
  type    = string
  default = ""
}
